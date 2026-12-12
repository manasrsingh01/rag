using LocalRag.Domain;
using Microsoft.EntityFrameworkCore;

namespace LocalRag.Application;

public sealed class RagDbContext(DbContextOptions<RagDbContext> options) : DbContext(options)
{
    public DbSet<Collection> Collections => Set<Collection>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<SourceTag> SourceTags => Set<SourceTag>();
    public DbSet<IgnoredFile> IgnoredFiles => Set<IgnoredFile>();
    public DbSet<Generation> Generations => Set<Generation>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Chunk> Chunks => Set<Chunk>();
    public DbSet<IndexVersion> IndexVersions => Set<IndexVersion>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<JobEvent> JobEvents => Set<JobEvent>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageSource> MessageSources => Set<MessageSource>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Collection>().HasIndex(x => x.Name).IsUnique();
        model.Entity<Document>().HasIndex(x => x.Sha256).IsUnique();
        model.Entity<IndexVersion>().HasIndex(x => x.IsActive).IsUnique().HasFilter("\"IsActive\" = 1");
        model.Entity<Source>(e =>
        {
            e.HasIndex(x => new { x.CollectionId, x.Path }).IsUnique();
            e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.PendingDocumentId).OnDelete(DeleteBehavior.SetNull);
        });
        model.Entity<SourceTag>(e => { e.HasKey(x => new { x.SourceId, x.Name }); e.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Cascade); });
        model.Entity<IgnoredFile>(e => { e.HasKey(x => new { x.CollectionId, x.PathHash }); e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade); });
        model.Entity<Generation>(e =>
        {
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<IndexVersion>().WithMany().HasForeignKey(x => x.IndexVersionId);
        });
        model.Entity<Section>().HasOne<Generation>().WithMany().HasForeignKey(x => x.GenerationId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<Chunk>(e =>
        {
            e.HasOne<Section>().WithMany().HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.GenerationId, x.Ordinal }).IsUnique();
        });
        model.Entity<Job>(e =>
        {
            e.HasIndex(x => new { x.State, x.NotBefore });
            e.HasOne<Generation>().WithMany().HasForeignKey(x => x.GenerationId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Conversation>(e =>
        {
            e.HasIndex(x => x.UpdatedAt);
            e.HasOne<Collection>().WithMany().HasForeignKey(x => x.CollectionId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<Message>().HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        model.Entity<MessageSource>(e =>
        {
            e.HasOne<Message>().WithMany().HasForeignKey(x => x.MessageId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<JobEvent>().HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
    }
}
