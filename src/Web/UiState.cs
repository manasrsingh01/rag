namespace LocalRag.Web;

public sealed record Toast(Guid Id, string Text, bool IsError);

/// <summary>Shared by the parts of one browser tab.</summary>
public sealed class UiState
{
    public Guid? CollectionId { get; private set; }
    public List<Toast> Toasts { get; } = [];
    public event Action? Changed;
    public event Action? LibraryChanged;

    public void Select(Guid? collection) { if (CollectionId == collection) return; CollectionId = collection; Changed?.Invoke(); }
    public void ConversationsChanged() => Changed?.Invoke();
    public void NotifyLibrary() => LibraryChanged?.Invoke();

    public void Say(string text, bool isError = false)
    {
        var toast = new Toast(Guid.NewGuid(), text, isError);
        Toasts.Add(toast);
        Changed?.Invoke();
        _ = RemoveLaterAsync(toast, isError ? 8000 : 4000);
    }
    public void Dismiss(Toast toast) { if (Toasts.Remove(toast)) Changed?.Invoke(); }
    private async Task RemoveLaterAsync(Toast toast, int delay) { await Task.Delay(delay); Dismiss(toast); }
}
