using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Foundation;

namespace HotelPriceMonitor.Controls;

[Flags]
public enum GrowlCardAutoClose
{
    None = 0,
    Attention = 1,
    Success = 2,
    Warning = 4,
    Error = 8,
    Info = 16,
    Default = Attention | Success | Info,
    All = Attention | Success | Warning | Error | Info
}

public enum GrowlCardSeverity
{
    Attention,
    Success,
    Warning,
    Error,
    Info
}

public enum GrowlPosition
{
    TopRight
}

public enum GrowlShowAnimation
{
    None,
    Fade,
    Slide
}

public enum GrowlCloseAnimation
{
    None,
    Fade,
    Slide
}

public sealed class GrowlOptions
{
    public string Title { get; set; } = string.Empty;
    public string SubTitle { get; set; } = string.Empty;
    public GrowlCardSeverity Severity { get; set; } = GrowlCardSeverity.Attention;
    public GrowlPosition? Position { get; set; }
    public GrowlShowAnimation? ShowAnimation { get; set; }
    public GrowlCloseAnimation? CloseAnimation { get; set; }
    public GrowlCardAutoClose AutoClose { get; set; } = GrowlCardAutoClose.Default;
    public TimeSpan AutoCloseDuration { get; set; } = TimeSpan.FromSeconds(5);
    public bool PauseAutoCloseOnPointerOver { get; set; } = true;
    public bool ShowCloseButton { get; set; } = true;
    public string? Key { get; set; }
}

public sealed class GrowlHandle
{
    internal GrowlHandle(GrowlHost host, GrowlCard card, GrowlPosition position)
    {
        Host = host;
        Card = card;
        Position = position;
    }

    public GrowlHost Host { get; }
    public GrowlCard Card { get; }
    public GrowlPosition Position { get; }
    public string Key { get; internal init; } = string.Empty;
    internal GrowlShowAnimation ShowAnimation { get; init; }
    internal GrowlCloseAnimation CloseAnimation { get; init; }
    public bool IsShown { get; internal set; }
    public bool IsClosed { get; private set; }

    public event TypedEventHandler<GrowlHandle, object?>? Closed;

    public void Close()
    {
        if (IsClosed) return;
        var queue = Card.DispatcherQueue;
        if (queue.HasThreadAccess)
            Host.Dismiss(this);
        else
            queue.TryEnqueue(() => { if (!IsClosed) Host.Dismiss(this); });
    }

    internal void ApplyOptions(GrowlOptions options)
    {
        if (IsClosed) return;
        var queue = Card.DispatcherQueue;
        void Apply()
        {
            Card.Title = options.Title;
            Card.SubTitle = options.SubTitle;
            Card.Severity = options.Severity;
            Card.ShowCloseButton = options.ShowCloseButton;
            Card.AutoClose = options.AutoClose;
            Card.AutoCloseDuration = options.AutoCloseDuration;
            Card.RestartAutoClose();
        }

        if (queue.HasThreadAccess)
            Apply();
        else
            queue.TryEnqueue(() => { if (!IsClosed) Apply(); });
    }

    internal void MarkClosed()
    {
        IsClosed = true;
        IsShown = false;
        Closed?.Invoke(this, null);
    }
}

public static class Growl
{
    private sealed class Entry(GrowlHost host, string key)
    {
        public WeakReference<GrowlHost> Host { get; } = new(host);
        public string Key { get; set; } = key;
        public GrowlHost? Target => Host.TryGetTarget(out var host) ? host : null;
    }

    private static readonly object Gate = new();
    private static readonly List<Entry> Entries = new();
    private static WeakReference<GrowlHost>? _default;

    public static GrowlHost? DefaultHost
    {
        get
        {
            lock (Gate)
            {
                Prune();
                if (_default is not null && _default.TryGetTarget(out var host))
                    return host;
                return Entries.Count > 0 ? Entries[0].Target : null;
            }
        }
    }

    public static void Register(GrowlHost host, string? key = null, bool isDefault = false)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (key is not null) host.HostKey = key;
        var hostKey = host.HostKey ?? string.Empty;

        lock (Gate)
        {
            Prune();
            if (hostKey.Length > 0)
                Entries.RemoveAll(e => e.Target != host && e.Key == hostKey);

            var entry = Find(host);
            if (entry is null)
                Entries.Add(new Entry(host, hostKey));
            else
                entry.Key = hostKey;

            if (isDefault)
                _default = new WeakReference<GrowlHost>(host);

            ClearStaleDefault();
        }
    }

    public static void Unregister(GrowlHost host)
    {
        lock (Gate)
        {
            Entries.RemoveAll(e => e.Target is null || e.Target == host);
            ClearStaleDefault();
        }
    }

    public static void SetDefault(GrowlHost host) => Register(host, null, true);

    public static GrowlHost? GetHost(string? key = null)
    {
        if (key is null) return DefaultHost;
        lock (Gate)
        {
            Prune();
            return Entries.Find(e => e.Key == key)?.Target;
        }
    }

    public static GrowlHandle Show(GrowlOptions options, string? hostKey = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var host = GetHost(hostKey) ?? throw new InvalidOperationException(
            hostKey is null ? "No GrowlHost is registered." : $"No GrowlHost is registered with key '{hostKey}'.");
        return host.Show(options);
    }

    internal static void UpdateKey(GrowlHost host, string key)
    {
        lock (Gate)
        {
            var entry = Find(host);
            if (entry is null) return;
            entry.Key = key;
            if (key.Length > 0)
                Entries.RemoveAll(e => e != entry && e.Key == key);
            ClearStaleDefault();
        }
    }

    private static Entry? Find(GrowlHost host) => Entries.Find(e => e.Target == host);

    private static void Prune()
    {
        Entries.RemoveAll(e => e.Target is null);
        ClearStaleDefault();
    }

    private static void ClearStaleDefault()
    {
        if (_default is not null && (!_default.TryGetTarget(out var host) || Find(host) is null))
            _default = null;
    }
}
