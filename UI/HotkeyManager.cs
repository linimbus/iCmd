using System.Runtime.InteropServices;
using System.Windows.Forms;
using iCmd.Core;

namespace iCmd.UI;

public sealed class HotkeyPressedEventArgs : EventArgs
{
    public HotkeyPressedEventArgs(string taskId, string hotkey)
    {
        TaskId = taskId;
        Hotkey = hotkey;
    }

    public string TaskId { get; }
    public string Hotkey { get; }
}

/// <summary>
/// 使用一个隐藏窗口接收 WM_HOTKEY，实现全局快捷键。
/// </summary>
public sealed class HotkeyManager : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;

    private readonly Dictionary<int, (string TaskId, string Hotkey)> _bindings = new();
    private int _nextId = 0x4000;
    private bool _disposed;

    public event EventHandler<HotkeyPressedEventArgs>? Pressed;

    public HotkeyManager()
    {
        CreateHandle(new CreateParams
        {
            Caption = "iCmd.HotkeyWindow",
            Style = 0
        });
    }

    /// <summary>重新注册所有任务的快捷键，返回注册失败的说明。</summary>
    public IReadOnlyList<string> Apply(IEnumerable<TaskDefinition> tasks)
    {
        if (_disposed) return Array.Empty<string>();

        UnregisterAll();
        var failures = new List<string>();

        foreach (var task in tasks)
        {
            if (!task.Enabled) continue;

            var text = task.Hotkey;
            if (string.IsNullOrWhiteSpace(text)) continue;

            if (!Hotkeys.TryParse(text, out var modifiers, out var virtualKey, out var error))
            {
                failures.Add($"{task.Name}：{error}");
                continue;
            }

            var id = _nextId++;
            if (!RegisterHotKey(Handle, id, modifiers | Hotkeys.ModNoRepeat, virtualKey))
            {
                failures.Add($"{task.Name}：" +
                             Loc.F("{0} 已被其他程序占用", Hotkeys.Format(modifiers, virtualKey)));
                continue;
            }

            _bindings[id] = (task.Id, Hotkeys.Format(modifiers, virtualKey));
        }

        return failures;
    }

    public void UnregisterAll()
    {
        if (_disposed) return;

        foreach (var id in _bindings.Keys)
        {
            try { UnregisterHotKey(Handle, id); }
            catch { }
        }

        _bindings.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            var id = m.WParam.ToInt32();
            if (_bindings.TryGetValue(id, out var binding))
                Pressed?.Invoke(this, new HotkeyPressedEventArgs(binding.TaskId, binding.Hotkey));

            return;
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed) return;

        UnregisterAll();
        _disposed = true;
        try { DestroyHandle(); } catch { }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
