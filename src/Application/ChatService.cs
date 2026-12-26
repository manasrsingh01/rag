using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;

namespace LocalRag.Application;

public sealed record AnswerStarted(Guid ConversationId, Guid MessageId) : AnswerEvent;
public sealed record AnswerFailed(string Error) : AnswerEvent;
public sealed record ConversationInfo(Guid Id, string Title, Guid CollectionId, string Collection, long UpdatedAt);
public sealed record ConversationDetail(ConversationInfo Info, IReadOnlyList<MessageDetail> Messages);
public sealed record MessageDetail(Message Message, IReadOnlyList<MessageSource> Sources);

/// <summary>Answers questions inside saved conversations.</summary>
public sealed class ChatService(IDbContextFactory<RagDbContext> factory, AskService ask, LibraryService library, AnswerVerifier verifier, ISystemStatus? status = null)
{
    /// <summary>The answer is saved as it ends, however it ends: finished, stopped by the caller, or failed.</summary>
    public async IAsyncEnumerable<AnswerEvent> AskAsync(Guid collectionId, Guid? conversationId, string question, [EnumeratorCancellation] CancellationToken ct, SearchFilter? filter = null)
    {
        question = question.Trim();
        if (question.Length == 0) throw new RagException("empty_question");
        if (question.Length > 8000) throw new RagException("question_too_long");

        string collection;
        List<Turn> history;
        Message message;
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            var conversation = conversationId is null ? null : await db.Conversations.SingleOrDefaultAsync(c => c.Id == conversationId, ct) ?? throw new RagException("unknown_conversation");
            var id = conversation?.CollectionId ?? collectionId; // a conversation never changes collection
            collection = (await db.Collections.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new RagException("unknown_collection")).Name;
            if (conversation is null) db.Add(conversation = new Conversation { CollectionId = id, Title = Shorten(question) });
            conversation.UpdatedAt = Clock.Now;
            history = conversationId is null ? [] : [.. (await db.Messages.AsNoTracking().Where(m => m.ConversationId == conversation.Id && m.State == MessageState.Done && !m.Erased)
                .OrderByDescending(m => m.Id).Take(3).ToListAsync(ct)).OrderBy(m => m.CreatedAt).Select(m => new Turn(m.Question, m.Answer))];
            db.Add(message = new Message { ConversationId = conversation.Id, Question = question, Filter = filter is { IsEmpty: false } ? filter.Describe() : "" });
            await db.SaveChangesAsync(ct);
        }
        yield return new AnswerStarted(message.ConversationId, message.Id);

        var text = new StringBuilder();
        IReadOnlyList<Passage> passages = [];
        AnswerDone? done = null;
        message.State = MessageState.Stopped;
        try
        {
            await using var events = ask.AskAsync(question, collection, history, ct, filter).GetAsyncEnumerator(ct);
            while (true)
            {
                AnswerEvent item;
                string? error = null;
                try { if (!await events.MoveNextAsync()) break; item = events.Current; }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    (message.State, message.ErrorCode) = (MessageState.Failed, await WhyAsync(e));
                    Telemetry.Failed("answer", message.ErrorCode);
                    item = new AnswerFailed(error = ErrorText.Explain(message.ErrorCode));
                }
                if (item is AnswerText part) text.Append(part.Text);
                if (item is AnswerRevised rewrite) text.Clear().Append(rewrite.Text);
                if (item is AnswerSources found) (passages, message.SearchedFor, message.RetrievalMs) = (found.Passages, found.SearchedFor, found.RetrievalMs);
                if (item is AnswerDone end) { done = end; message.State = MessageState.Done; break; }
                yield return item;
                if (error is not null) break;
            }
        }
        finally
        {
            message.Answer = done?.Answer ?? text.ToString().Trim();
            (message.Refused, message.Problems, message.FirstTokenMs, message.TotalMs) = (done?.Refused ?? false, string.Join('\n', done?.Problems ?? []), done?.FirstTokenMs, done?.TotalMs ?? 0);
            // Checked during the answer, so the check is not run again when the answer is shown.
            if (done?.Claims is { Count: > 0 } claims) message.Claims = JsonSerializer.Serialize(claims, AnswerVerifier.Json);
            await SaveAsync(message, passages);
        }
        if (done is not null) yield return done; // after saving, so a reader can load it at once
    }

    /// <summary>Names the service that is down, so the user knows what to do.</summary>
    private async Task<string> WhyAsync(Exception error)
    {
        if (!SafeError.IsOutage(error) || status is null) return SafeError.Describe(error);
        var down = (await status.GetAsync(CancellationToken.None)).FirstOrDefault(s => !s.Running && s.Detail is null && s.Name != "Importer");
        return down is null ? "service_unavailable" : $"{down.Name.ToLowerInvariant().Replace(' ', '_')}_unavailable";
    }

    private async Task SaveAsync(Message message, IReadOnlyList<Passage> passages)
    {
        await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        if (!await db.Messages.AnyAsync(m => m.Id == message.Id)) return; // the conversation was deleted meanwhile
        var ids = passages.Select(p => p.DocumentId).Distinct().ToList();
        if (await db.Documents.CountAsync(d => ids.Contains(d.Id) && !d.Deleting) < ids.Count)
        {
            // A document was deleted while its text was being used.
            (message.Erased, message.Answer, message.SearchedFor, message.Filter, message.Problems) = (true, "", "", "", "");
            passages = [];
        }
        var cited = CitationChecker.Labels(message.Answer).ToHashSet();
        db.Update(message);
        db.AddRange(passages.Select((p, i) => new MessageSource
        {
            MessageId = message.Id, DocumentId = p.DocumentId, Number = i + 1, Cited = cited.Contains(p.Label), Title = p.Title, Path = p.Path, HeadingPath = p.HeadingPath,
            PageStart = p.PageStart, PageEnd = p.PageEnd, Text = p.Text, Tokens = p.Tokens, Score = p.Score, Changed = p.Changed,
        }));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    /// <summary>Checks a finished answer against the sources it cites, and saves the result.</summary>
    /// <returns>The statements, or null when there is nothing to check.</returns>
    public async Task<IReadOnlyList<CheckedClaim>?> CheckAsync(Guid messageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var message = await db.Messages.AsNoTracking().SingleOrDefaultAsync(m => m.Id == messageId, ct);
        if (message is not { State: MessageState.Done, Refused: false, Erased: false }) return null;
        if (message.Claims is not null) return AnswerVerifier.Read(message.Claims);
        var sources = await db.MessageSources.AsNoTracking().Where(s => s.MessageId == messageId).OrderBy(s => s.Number).ToListAsync(ct);
        if (sources.Any(s => s.Cited)) sources.RemoveAll(s => !s.Cited);
        var claims = await verifier.CheckAsync(message.Answer, [.. sources.Select(s => ($"S{s.Number}", AnswerVerifier.Dated(s.Title, s.Changed), s.HeadingPath, s.Text))], ct);
        if (claims is null) return null;
        // An answer that was erased meanwhile stays erased.
        var saved = await db.Messages.Where(m => m.Id == messageId && !m.Erased).ExecuteUpdateAsync(s => s.SetProperty(m => m.Claims, JsonSerializer.Serialize(claims, AnswerVerifier.Json)), ct);
        return saved > 0 ? claims : null;
    }

    public async Task<IReadOnlyList<ConversationInfo>> ListAsync(int limit, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await (from c in db.Conversations join k in db.Collections on c.CollectionId equals k.Id orderby c.UpdatedAt descending
                      select new ConversationInfo(c.Id, c.Title, k.Id, k.Name, c.UpdatedAt)).Take(limit).ToListAsync(ct);
    }

    public async Task<ConversationDetail?> GetAsync(Guid id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var info = await (from c in db.Conversations join k in db.Collections on c.CollectionId equals k.Id where c.Id == id
                          select new ConversationInfo(c.Id, c.Title, k.Id, k.Name, c.UpdatedAt)).SingleOrDefaultAsync(ct);
        if (info is null) return null;
        var messages = await db.Messages.AsNoTracking().Where(m => m.ConversationId == id).OrderBy(m => m.Id).ToListAsync(ct);
        var sources = (await db.MessageSources.AsNoTracking().Where(s => db.Messages.Any(m => m.Id == s.MessageId && m.ConversationId == id)).OrderBy(s => s.Number).ToListAsync(ct)).ToLookup(s => s.MessageId);
        return new(info, [.. messages.Select(m => new MessageDetail(m, [.. sources[m.Id]]))]);
    }

    /// <param name="id">One conversation, or null for all of them.</param>
    public async Task<int> DeleteAsync(Guid? id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var count = await db.Conversations.Where(c => id == null || c.Id == id).ExecuteDeleteAsync(ct);
        await library.ScrubAsync(ct);
        return count;
    }

    public async Task<bool> RateAsync(Guid messageId, int? rating, string? note, CancellationToken ct)
    {
        if (rating is not (null or 1 or -1) || note?.Length > 2000) throw new RagException("invalid_feedback");
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Messages.Where(m => m.Id == messageId).ExecuteUpdateAsync(s => s.SetProperty(m => m.Rating, rating).SetProperty(m => m.Note, note), ct) > 0;
    }

    /// <summary>Answers that were being written when the program stopped will never finish.</summary>
    public async Task CloseInterruptedAsync(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Messages.Where(m => m.State == MessageState.Answering).ExecuteUpdateAsync(s => s.SetProperty(m => m.State, MessageState.Stopped), ct);
    }

    private static string Shorten(string text)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= 70 ? text : text[..70].TrimEnd() + "…";
    }
}
