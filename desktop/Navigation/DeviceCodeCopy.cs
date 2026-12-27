using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace JimmCL.Desktop;

// One coordinator per displayed user_code. Nothing here receives the polling
// device_code or credentials. The delegates also allow tests without an OS clipboard.
internal sealed class DeviceCodeCopy(Func<bool> current, Func<Task<bool>> write, Action<bool> feedback,
    Action open, Func<int, Task>? wait = null)
{
    // An OS write already in flight cannot be undone. Serialize writes so a
    // late completion never overwrites a newer authorization's clipboard.
    private static readonly SemaphoreSlim Writer = new(1, 1);
    private readonly Func<int, Task> delay = wait ?? Task.Delay;
    private Task? pending;
    private bool started;
    private bool opened;

    // Resolve the owning window's clipboard on every attempt. The browser can
    // take focus without invalidating the still-visible authorization dialog.
    internal static async Task<bool> WriteAsync(Window owner, string userCode)
    {
        if (string.IsNullOrWhiteSpace(userCode) || owner.Clipboard is not { } clipboard) return false;
        if (OperatingSystem.IsWindows())
        {
            // Same platform marker as PageLinkServers.Lolia.DeviceCodeData.
            var item = DataTransferItem.CreateText(userCode);
            item.Set(DataFormat.CreateBytesPlatformFormat("ExcludeClipboardContentFromMonitorProcessing"), new byte[] { 1 });
            var data = new DataTransfer();
            data.Add(item);
            await clipboard.SetDataAsync(data);
        }
        else await clipboard.SetTextAsync(userCode);
        return true;
    }

    // A manual click during an automatic write joins it instead of competing.
    internal Task CopyAsync() => pending is { IsCompleted: false } ? pending : pending = TryCopyAsync();

    private async Task TryCopyAsync()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            if (!current()) return;
            if (attempt > 0) await delay(60 << (attempt - 1));
            if (!current()) return;
            bool copied;
            await Writer.WaitAsync();
            try
            {
                if (!current()) return;
                copied = await write();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Clipboard errors may contain private data. Do not log or display them.
                copied = false;
            }
            finally { Writer.Release(); }
            if (!current()) return;
            if (copied || attempt == 3)
            {
                feedback(copied);
                return;
            }
        }
    }

    internal async Task StartAsync(int openDelay = 0)
    {
        if (started || !current()) return;
        started = true;
        // Microsoft waits two seconds before opening, Lolia opens immediately.
        // Both copy first, while the owner still has foreground access.
        Task due = openDelay > 0 ? delay(openDelay) : Task.CompletedTask;
        await CopyAsync();
        await due;
        if (!opened) await OpenAsync();
    }

    internal async Task OpenAsync()
    {
        if (!current()) return;
        bool alreadyOpen = opened;
        await (pending ?? CopyAsync());
        if (!current() || !alreadyOpen && opened) return;
        opened = true;
        open();
    }
}
