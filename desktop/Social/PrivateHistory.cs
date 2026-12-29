using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Threading;

namespace JimmCL.Desktop.Social;

internal sealed partial class SocialService
{
    // A snapshot never contains drafts, live presence, invites, network addresses or credentials.
    sealed record History(ChatLine[] Messages,int? Face,string Pixels);
    sealed record PendingHistory(Conversation Chat,History Snapshot);
    readonly Dictionary<(Guid Network,string Pin),PendingHistory> pendingHistory = [];
    readonly Lock archiveIo = new();
    readonly TaskCompletionSource exiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Task? historyWriter;

    static bool ArchiveError(Exception error) => error is InvalidDataException or IOException or UnauthorizedAccessException
        or CryptographicException or JsonException or ArgumentException;

    Conversation RestoreChat(string pin) => ReadChat(storage!,ActiveNetwork!.Id,pin);

    Conversation ReadChat(SocialStorage store,Guid network,string pin)
    {
        try
        {
            History? saved;
            lock (pendingHistory) saved = pendingHistory.GetValueOrDefault((network,pin))?.Snapshot;
            if (saved == null)
            {
                byte[]? bytes;
                lock (archiveIo) bytes = store.ReadArchive(network,pin);
                if (bytes == null) return new();
                try { saved = JsonSerializer.Deserialize<History>(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            if (saved?.Messages is not { Length: <= Conversation.HistoryLimit } ||
                saved.Face is < 0 or >= FriendCode.FaceCount || saved.Pixels != "" && !ProfileFace.Valid(saved.Pixels))
                throw new InvalidDataException();
            var chat = new Conversation { FaceOverride = saved.Face, FacePixels = saved.Pixels };
            var ids = new HashSet<Guid>();
            foreach (var line in saved.Messages)
            {
                if (line == null || line.Id == Guid.Empty || !ids.Add(line.Id) || line.Time == default ||
                    !Enum.IsDefined(line.Receipt) || !ValidText(line.Text) || line.Text != SingleLine(line.Text))
                    throw new InvalidDataException();
                // A previous connection can no longer acknowledge or resend a pending message.
                chat.Add(line.Receipt == Receipt.Pending ? line with { Receipt = Receipt.Unconfirmed } : line);
            }
            return chat;
        }
        catch (Exception error) when (ArchiveError(error))
        {
            // Do not overwrite an unreadable archive or block the rest of the contact list.
            return new() { HistoryUnavailable = true, ArchiveUnreadable = true };
        }
    }

    void Remember(string pin,Conversation chat)
    {
        if (disposed || chat.ArchiveUnreadable || storage is not { } store || ActiveNetwork is not { } network) return;
        var snapshot = new History(chat.Lines.ToArray(),chat.FaceOverride,chat.PresetPending ? "" : chat.FacePixels);
        lock (pendingHistory)
        {
            pendingHistory[(network.Id,pin)] = new(chat,snapshot);
            historyWriter ??= Task.Run(() => SaveHistoryAsync(store));
        }
    }

    async Task SaveHistoryAsync(SocialStorage store)
    {
        while (true)
        {
            // Coalesce bursts and their receipts without performing serialization or disk I/O on the UI thread.
            if (!exiting.Task.IsCompleted) await Task.WhenAny(exiting.Task,Task.Delay(250)).ConfigureAwait(false);
            KeyValuePair<(Guid Network,string Pin),PendingHistory>[] batch;
            lock (pendingHistory) batch = pendingHistory.ToArray();
            foreach (var (key,entry) in batch)
            {
                bool failed = false;
                try
                {
                    byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(entry.Snapshot);
                    try { lock (archiveIo) store.WriteArchive(key.Network,key.Pin,bytes); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
                catch (Exception error) when (ArchiveError(error)) { failed = true; }
                lock (pendingHistory)
                {
                    if (!ReferenceEquals(pendingHistory.GetValueOrDefault(key),entry)) continue;
                    pendingHistory.Remove(key);
                }
                if (!disposed) Dispatcher.UIThread.Post(() =>
                {
                    if (disposed || entry.Chat.HistoryUnavailable == failed) return;
                    entry.Chat.HistoryUnavailable = failed;
                    Changed?.Invoke();
                });
            }
            lock (pendingHistory)
            {
                if (pendingHistory.Count != 0) continue;
                historyWriter = null;
                return;
            }
        }
    }

    void FinishHistoryWrites()
    {
        exiting.TrySetResult();
        Task? writer;
        lock (pendingHistory) writer = historyWriter;
        writer?.GetAwaiter().GetResult();
    }
}
