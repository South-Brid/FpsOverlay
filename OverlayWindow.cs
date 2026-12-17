namespace FpsOverlay;

/// <summary>
/// 透明、置顶、不抢焦点的分层窗口。内容由调用方画成位图后整块提交，没有控件树负担。
/// 平时鼠标穿透（锁定）；解锁后可以用鼠标左键拖动，松手时通过 Moved 事件报告新位置。
/// 同时作为全局热键的接收窗口。
/// </summary>
sealed class OverlayWindow : NativeWindow, IDisposable
{
    public event Action<int>? HotkeyPressed;
    /// <summary>拖动结束，参数是窗口左上角的屏幕坐标。</summary>
    public event Action<int, int>? Moved;

    public bool Visible { get; private set; }
    public bool Dragging { get; private set; }

    bool _interactive;
    Native.POINT _dragCursor, _dragOrigin;

    public OverlayWindow()
    {
        CreateHandle(new CreateParams
        {
            Caption = "FpsOverlay",
            Style = Native.WS_POPUP,
            ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST |
                      Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
            X = 0, Y = 0, Width = 1, Height = 1,
        });
    }

    /// <summary>true = 解锁，窗口接收鼠标可拖动；false = 锁定，鼠标穿透到下面的游戏。</summary>
    public void SetInteractive(bool on)
    {
        if (on == _interactive) return;
        _interactive = on;
        long ex = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64();
        ex = on ? ex & ~(long)Native.WS_EX_TRANSPARENT : ex | (long)Native.WS_EX_TRANSPARENT;
        Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(ex));
        if (!on && Dragging) EndDrag(false);
    }

    public void Present(Bitmap bmp, int w, int h, int x, int y)
    {
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(memDc, hBmp);
        try
        {
            var size = new Native.SIZE { Cx = w, Cy = h };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            if (Dragging)
            {
                // 拖动中只换内容，位置由鼠标决定
                Native.UpdateLayeredWindowInPlace(Handle, screenDc, IntPtr.Zero, ref size, memDc, ref src, 0, ref blend, 2);
            }
            else
            {
                var dst = new Native.POINT { X = x, Y = y };
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2);
            }
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBmp);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }

        if (!Visible)
        {
            Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
            Visible = true;
        }
        // 游戏窗口切换后可能盖住悬浮窗，每次刷新重新声明置顶，开销可忽略
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void Hide()
    {
        if (!Visible) return;
        if (Dragging) EndDrag(false);
        Native.ShowWindow(Handle, Native.SW_HIDE);
        Visible = false;
    }

    void EndDrag(bool report)
    {
        Dragging = false;
        Native.ReleaseCapture();
        if (report && Native.GetWindowRect(Handle, out var r)) Moved?.Invoke(r.Left, r.Top);
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case Native.WM_HOTKEY:
                HotkeyPressed?.Invoke((int)m.WParam);
                break;

            case Native.WM_SETCURSOR when _interactive:
                Cursor.Current = Cursors.SizeAll;
                m.Result = new IntPtr(1);
                return;

            case Native.WM_LBUTTONDOWN when _interactive:
                if (Native.GetCursorPos(out _dragCursor) && Native.GetWindowRect(Handle, out var r))
                {
                    _dragOrigin = new Native.POINT { X = r.Left, Y = r.Top };
                    Dragging = true;
                    Native.SetCapture(Handle);
                }
                return;

            case Native.WM_MOUSEMOVE when Dragging:
                if (Native.GetCursorPos(out var p))
                    Native.SetWindowPos(Handle, IntPtr.Zero, _dragOrigin.X + p.X - _dragCursor.X, _dragOrigin.Y + p.Y - _dragCursor.Y,
                        0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                return;

            case Native.WM_LBUTTONUP when Dragging:
                EndDrag(true);
                return;
        }
        base.WndProc(ref m);
    }

    public void Dispose() => DestroyHandle();
}
