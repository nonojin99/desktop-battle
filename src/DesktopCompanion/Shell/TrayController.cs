using System.Drawing;
using System.IO;
using DesktopCompanion.Core.Contracts;
using Forms = System.Windows.Forms;

namespace DesktopCompanion.Shell;

/// <summary>
/// WinForms NotifyIcon tray controller building its ContextMenuStrip dynamically
/// from ordered platform-agnostic TrayItemSpec sections.
/// </summary>
internal sealed class TrayController : ITrayMenuService, IDisposable
{
    private sealed record SectionEntry(string ModuleId, int Order, Func<IReadOnlyList<TrayItemSpec>> Builder);

    private readonly IUiDispatcher _ui;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Icon? _appIcon;
    private readonly List<SectionEntry> _sections = new();
    private bool _rebuildPending;
    private bool _rebuildDeferred;
    private Forms.ContextMenuStrip? _deferredOpenMenu;
    private bool _disposed;

    public event Action? TrayDoubleClicked;

    public TrayController(ResourceResolver resources, IUiDispatcher ui)
    {
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));

        using Stream? iconStream = resources.OpenStream("app.ico");
        _appIcon = iconStream is not null ? new Icon(iconStream) : SystemIcons.Application;

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _appIcon,
            Text = "DesktopCompanion (SSJ Goku)",
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => _ui.Post(() => TrayDoubleClicked?.Invoke());
    }

    public void SetTooltip(string text)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        // NotifyIcon.Text limit is 63 characters in WinForms.
        string safe = text.Length > 63 ? text[..63] : text;
        _ui.Post(() =>
        {
            if (!_disposed)
            {
                _notifyIcon.Text = safe;
            }
        });
    }

    public void ShowBalloonTip(string title, string text, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info)
    {
        if (_disposed)
        {
            return;
        }

        _ui.Post(() =>
        {
            if (!_disposed)
            {
                _notifyIcon.ShowBalloonTip(3000, title, text, icon);
            }
        });
    }

    public void RegisterSection(string moduleId, int order, Func<IReadOnlyList<TrayItemSpec>> builder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(builder);

        _sections.RemoveAll(s => string.Equals(s.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));
        _sections.Add(new SectionEntry(moduleId, order, builder));
        _sections.Sort((a, b) => a.Order.CompareTo(b.Order));
        RequestRebuild();
    }

    public void UnregisterSection(string moduleId)
    {
        if (_sections.RemoveAll(s => string.Equals(s.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase)) > 0)
        {
            RequestRebuild();
        }
    }

    public void RequestRebuild()
    {
        if (_disposed || _rebuildPending)
        {
            return;
        }

        _rebuildPending = true;
        _ui.Post(() =>
        {
            _rebuildPending = false;
            if (!_disposed)
            {
                RebuildMenu();
            }
        });
    }

    private void RebuildMenu()
    {
        if (_notifyIcon.ContextMenuStrip is { Visible: true } openMenu)
        {
            _rebuildDeferred = true;
            if (!ReferenceEquals(_deferredOpenMenu, openMenu))
            {
                if (_deferredOpenMenu is not null)
                {
                    _deferredOpenMenu.Closed -= OnOpenMenuClosed;
                }

                _deferredOpenMenu = openMenu;
                openMenu.Closed += OnOpenMenuClosed;
            }

            return;
        }

        _rebuildDeferred = false;
        if (_deferredOpenMenu is not null)
        {
            _deferredOpenMenu.Closed -= OnOpenMenuClosed;
            _deferredOpenMenu = null;
        }

        var menu = new Forms.ContextMenuStrip();
        bool addedAny = false;

        for (int s = 0; s < _sections.Count; s++)
        {
            IReadOnlyList<TrayItemSpec> specs;
            try
            {
                specs = _sections[s].Builder();
            }
            catch (Exception ex)
            {
                Log.Error($"Tray section '{_sections[s].ModuleId}' failed to build.", ex);
                continue;
            }

            if (specs.Count == 0)
            {
                continue;
            }

            if (addedAny)
            {
                menu.Items.Add(new Forms.ToolStripSeparator());
            }

            for (int i = 0; i < specs.Count; i++)
            {
                menu.Items.Add(CreateToolStripItem(specs[i]));
            }

            addedAny = true;
        }

        Forms.ContextMenuStrip? old = _notifyIcon.ContextMenuStrip;
        _notifyIcon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private void OnOpenMenuClosed(object? sender, Forms.ToolStripDropDownClosedEventArgs e)
    {
        if (sender is Forms.ContextMenuStrip closedMenu)
        {
            closedMenu.Closed -= OnOpenMenuClosed;
            if (ReferenceEquals(_deferredOpenMenu, closedMenu))
            {
                _deferredOpenMenu = null;
            }
        }

        if (_disposed || !_rebuildDeferred)
        {
            return;
        }

        _rebuildDeferred = false;
        RequestRebuild();
    }

    private Forms.ToolStripItem CreateToolStripItem(TrayItemSpec spec)
    {
        if (spec.Kind == TrayItemKind.Separator)
        {
            return new Forms.ToolStripSeparator();
        }

        string label = string.IsNullOrWhiteSpace(spec.ShortcutHint)
            ? spec.Label
            : $"{spec.Label}\t({spec.ShortcutHint})";

        var item = new Forms.ToolStripMenuItem(label)
        {
            Enabled = spec.IsEnabled,
            Checked = spec.IsChecked
        };

        if (spec.Kind == TrayItemKind.Submenu && spec.Children is { Count: > 0 })
        {
            for (int i = 0; i < spec.Children.Count; i++)
            {
                item.DropDownItems.Add(CreateToolStripItem(spec.Children[i]));
            }
        }
        else if (spec.OnClick is not null)
        {
            Action onClick = spec.OnClick;
            item.Click += (_, _) => _ui.Post(onClick);
        }

        return item;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _rebuildDeferred = false;
        if (_deferredOpenMenu is not null)
        {
            _deferredOpenMenu.Closed -= OnOpenMenuClosed;
            _deferredOpenMenu = null;
        }

        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        if (_appIcon is not null && !ReferenceEquals(_appIcon, SystemIcons.Application))
        {
            _appIcon.Dispose();
        }
    }
}
