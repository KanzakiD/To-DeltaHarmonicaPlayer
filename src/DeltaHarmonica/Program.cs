using System.Runtime.InteropServices;
using DeltaHarmonica.UI;

namespace DeltaHarmonica;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // 离屏绘制。注意：主窗体没有系统标题栏后，DrawToBitmap 会连带把标题栏那层画进客户区，
        // 顶部会出现灰底与半截图标；要看真实顶栏请用 --shot-real
        if (args.Length >= 2 && args[0] == "--shot")
        {
            RunScreenshot(args[1], realScreen: false);
            return;
        }

        // 真实屏幕截图：走 GDI 抓屏，能反映原生控件的实际绘制与遮挡。
        // --shot 走 DrawToBitmap，按控件顺序重绘，看不出原生控件之间的覆盖问题。
        if (args.Length >= 2 && args[0] == "--shot-real")
        {
            RunScreenshot(args[1], realScreen: true);
            return;
        }

        // 验证最小窗口尺寸下的布局
        if (args.Length >= 4 && args[0] == "--shot-real-size" &&
            int.TryParse(args[1], out var shotWidth) && int.TryParse(args[2], out var shotHeight))
        {
            RunScreenshot(args[3], realScreen: true, width: shotWidth, height: shotHeight);
            return;
        }

        // 验证曲库搜索：设置搜索词后抓图。列表与面板都是自绘，用 DrawToBitmap 就够，
        // 也不受这个环境里浏览器抢前台影响。
        if (args.Length >= 3 && args[0] == "--shot-search")
        {
            RunScreenshot(args[2], realScreen: false, search: args[1]);
            return;
        }

        // 验证滚轮滚动真的生效：向列表发真实 WM_MOUSEWHEEL 并读回位置
        if (args.Length >= 1 && args[0] == "--wheel-test")
        {
            RunWheelTest();
            return;
        }

        // 验证无系统标题栏窗口的命中测试：顶栏能拖动、边缘能缩放、按钮能点
        if (args.Length >= 1 && args[0] == "--chrome-test")
        {
            RunChromeTest();
            return;
        }

        // 验证演奏的每个停止入口都能停（DryRun，不注入键鼠）
        if (args.Length >= 1 && args[0] == "--game-test")
        {
            RunGameTest();
            return;
        }

        // 验证收藏筛选的选中态：切到收藏视图后抓真实屏幕
        if (args.Length >= 2 && args[0] == "--shot-fav")
        {
            RunScreenshot(args[1], realScreen: true, favoritesOnly: true);
            return;
        }

        // 验证背景设置对话框：直接打开并抓真实屏幕
        if (args.Length >= 2 && args[0] == "--shot-bg-settings")
        {
            RunBackgroundSettingsShot(args[1], args.Skip(2).ToArray());
            return;
        }

        // 验证拖动滚动条时列表是否立刻跟随
        if (args.Length >= 1 && args[0] == "--drag-test")
        {
            RunDragTest();
            return;
        }

        // 验证曲库滚动后行背景是否仍与窗口位置对齐
        if (args.Length >= 2 && args[0] == "--scroll-shot")
        {
            RunScrollShot(args[1]);
            return;
        }

        // 打印各区域矩形，供文档配图的标注坐标使用
        if (args.Length >= 1 && args[0] == "--dump-layout")
        {
            var runForm = new MainForm();
            runForm.Shown += (_, _) =>
            {
                foreach (var (name, rect) in runForm.LayoutRegions())
                    Console.WriteLine($"{name} {rect.X} {rect.Y} {rect.Width} {rect.Height}");
                runForm.Close();
            };
            Application.Run(runForm);
            return;
        }

        // 用 DWM 合成结果截图（不需要窗口在前台，也不会重复画标题栏）
        if (args.Length >= 2 && args[0] == "--shot-dwm")
        {
            RunDwmScreenshot(args[1]);
            return;
        }

        // 自测快捷键设置对话框：录制、校验、恢复默认
        if (args.Length >= 1 && args[0] == "--hotkey-test")
        {
            RunHotkeyDialogTest();
            return;
        }

        // 看快捷键设置对话框的布局
        if (args.Length >= 2 && args[0] == "--shot-hotkey")
        {
            RunHotkeyDialogShot(args[1]);
            return;
        }

        // 验证预览的拖动与滚轮缩放真的生效
        if (args.Length >= 1 && args[0] == "--bg-test")
        {
            RunBackgroundInteractionTest();
            return;
        }

        Application.Run(new MainForm());
    }

    /// <summary>开发期自测：确认曲库列表能响应滚轮，滚动条跟随，边界正确。</summary>
    /// <summary>
    /// 开发期自测：发真实 WM_NCHITTEST，确认没有系统标题栏、顶栏可拖动、边缘可缩放、按钮可点。
    /// </summary>
    private static void RunChromeTest()
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            var exit = 0;
            try
            {
                foreach (var line in form.RunChromeSelfTest())
                {
                    Console.WriteLine(line);
                    if (line.StartsWith("FAIL", StringComparison.Ordinal)) exit = 1;
                }
            }
            finally
            {
                form.Close();
            }
            Environment.ExitCode = exit;
        };
        Application.Run(form);
    }

    /// <summary>
    /// 开发期自测：走一遍「开始演奏 → 各个停止入口」，确认停止不只靠 F8。
    /// 内部用 DryRun，不注入任何键鼠。
    /// </summary>
    private static void RunGameTest()
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            var exit = 0;
            try
            {
                foreach (var line in form.RunGameSelfTest())
                {
                    Console.WriteLine(line);
                    if (line.StartsWith("FAIL", StringComparison.Ordinal)) exit = 1;
                }
            }
            finally
            {
                form.Close();
            }
            Environment.ExitCode = exit;
        };
        Application.Run(form);
    }

    private static void RunWheelTest()
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            var exit = 0;
            try
            {
                foreach (var line in form.RunWheelSelfTest())
                {
                    Console.WriteLine(line);
                    if (line.StartsWith("FAIL", StringComparison.Ordinal)) exit = 1;
                }
            }
            finally
            {
                form.Close();
            }
            Environment.ExitCode = exit;
        };
        Application.Run(form);
    }

    /// <summary>
    /// 开发期自测：向预览控件发真实鼠标消息，确认拖动改位置、滚轮改缩放。
    /// 不直接改 settings —— 那样测不出消息处理有没有接上。
    /// </summary>
    private static void RunBackgroundInteractionTest()
    {
        var form = new Form
        {
            Text = "背景交互自测",
            ClientSize = new Size(640, 480),
            StartPosition = FormStartPosition.CenterScreen,
        };
        var settings = new UI.BackgroundSettings();
        var bmp = new Bitmap(400, 600);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(24, 138, 150));
            using var brush = new SolidBrush(Color.FromArgb(122, 72, 158));
            g.FillRectangle(brush, 300, 0, 100, 600);
        }
        var art = new UI.BackgroundArt(bmp, settings);
        var preview = new UI.BackgroundPreview { Dock = DockStyle.Fill, Art = art };
        form.Controls.Add(preview);

        form.Shown += (_, _) =>
        {
            var exit = 0;
            void Check(bool ok, string name)
            {
                Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
                if (!ok) exit = 1;
            }

            SendMessage(preview.Handle, 0x0201, (IntPtr)1, MakeLParam(200, 200));   // LBUTTONDOWN
            SendMessage(preview.Handle, 0x0200, (IntPtr)1, MakeLParam(260, 240));   // MOUSEMOVE
            SendMessage(preview.Handle, 0x0202, IntPtr.Zero, MakeLParam(260, 240)); // LBUTTONUP
            Check(settings.OffsetX > 0.05f, $"拖动后水平位置变化：{settings.OffsetX:0.###}");
            Check(settings.OffsetY > 0.05f, $"拖动后垂直位置变化：{settings.OffsetY:0.###}");

            var beforeZoom = settings.Zoom;
            var screen = preview.PointToScreen(new Point(320, 240));
            var wheel = (IntPtr)((120 & 0xFFFF) << 16);
            SendMessage(preview.Handle, 0x020A, wheel, MakeLParam(screen.X, screen.Y)); // MOUSEWHEEL
            Check(settings.Zoom > beforeZoom, $"滚轮放大：{beforeZoom:0.###} → {settings.Zoom:0.###}");
            Check(Math.Abs(settings.Zoom / beforeZoom - 1.1f) < 0.02f, "滚轮步进约 10%");

            form.Close();
            Environment.ExitCode = exit;
        };

        Application.Run(form);
        bmp.Dispose();
        art.Dispose();
    }

    /// <summary>开发期核对背景设置对话框：打开后抓真实屏幕。可传 zoom offx offy 预览指定位置。</summary>
    private static void RunBackgroundSettingsShot(string path, string[] state)
    {
        var settings = UI.BackgroundSettings.Load();
        if (state.Length >= 3 &&
            float.TryParse(state[0], out var zoom) &&
            float.TryParse(state[1], out var offX) &&
            float.TryParse(state[2], out var offY))
        {
            settings.Zoom = zoom;
            settings.OffsetX = offX;
            settings.OffsetY = offY;
            settings.Normalize();
        }
        var art = UI.BackgroundArt.TryLoad(settings.ResolveImagePath(), settings);
        var form = new UI.BackgroundSettingsDialog(art, settings);
        form.Shown += (_, _) =>
        {
            SetForegroundWindow(form.Handle);
            var timer = new System.Windows.Forms.Timer { Interval = 1200 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    var rect = form.Bounds;
                    using var bitmap = new Bitmap(rect.Width, rect.Height);
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        g.CopyFromScreen(rect.Location, Point.Empty, rect.Size);
                    }
                    bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                finally
                {
                    form.Close();
                }
            };
            timer.Start();
        };
        Application.Run(form);
    }

    /// <summary>开发期核对：抓 DWM 合成结果，用于生成文档配图。</summary>
    private static void RunDwmScreenshot(string path)
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            var timer = new System.Windows.Forms.Timer { Interval = 900 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    form.CaptureDwm(path);
                }
                finally
                {
                    form.Close();
                }
            };
            timer.Start();
        };
        Application.Run(form);
    }

    /// <summary>开发期自测：快捷键设置对话框的录制与校验逻辑。</summary>
    private static void RunHotkeyDialogTest()
    {
        UI.Theme.InitFonts();
        using var dialog = new UI.HotkeySettingsDialog(0x75, 0x77);
        var exit = 0;
        foreach (var line in dialog.RunSelfTest())
        {
            Console.WriteLine(line);
            if (line.StartsWith("FAIL", StringComparison.Ordinal)) exit = 1;
        }
        Environment.ExitCode = exit;
    }

    /// <summary>开发期核对：快捷键设置对话框的布局与字号。</summary>
    private static void RunHotkeyDialogShot(string path)
    {
        UI.Theme.InitFonts();
        var form = new UI.HotkeySettingsDialog(0x75, 0x77);
        form.Shown += (_, _) =>
        {
            SetForegroundWindow(form.Handle);
            var timer = new System.Windows.Forms.Timer { Interval = 1200 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    // 这个环境浏览器/微信常抢前台；这个对话框全是 WinForms 控件，离屏绘制更可靠
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
                    bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                finally
                {
                    form.Close();
                }
            };
            timer.Start();
        };
        Application.Run(form);
    }

    /// 开发期核对拖动：向自绘滚动条发真实的按下 / 移动 / 抬起消息，
    /// 逐步检查列表首行是否已经跟上滚动条，并记录整段耗时。
    /// </summary>
    private static void RunDragTest()
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            var settle = new System.Windows.Forms.Timer { Interval = 1200 };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                var bar = form.ListScrollBar;
                var hwnd = bar.Handle;
                var width = bar.ClientSize.Width;
                var height = bar.ClientSize.Height;
                var x = width / 2;

                SendMessage(hwnd, 0x0201 /* WM_LBUTTONDOWN */, (IntPtr)1, MakeLParam(x, 4));
                var steps = 60;
                var worstLag = 0;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (var i = 1; i <= steps; i++)
                {
                    var y = height * i / steps;
                    SendMessage(hwnd, 0x0200 /* WM_MOUSEMOVE */, (IntPtr)1, MakeLParam(x, y));
                    Application.DoEvents();   // 真实拖动时消息泵是活的，这里也给它机会
                    // 节流允许列表短暂落后，但不能落下超过一屏，否则拖动就是"没反应"
                    var lag = Math.Abs(bar.TopIndex - form.LibraryTopIndex);
                    if (lag > worstLag) worstLag = lag;
                }
                watch.Stop();
                SendMessage(hwnd, 0x0202 /* WM_LBUTTONUP */, IntPtr.Zero, MakeLParam(x, height - 2));

                // 让节流定时器把最后一帧补上
                for (var i = 0; i < 25; i++)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                var barTop = bar.TopIndex;
                var listTop = form.LibraryTopIndex;
                var visible = Math.Max(1, form.LibraryVisibleRows);
                Console.WriteLine($"{(worstLag <= visible ? "PASS" : "FAIL")} 拖动中列表最多落后 {worstLag} 行（一屏 {visible} 行）");
                Console.WriteLine($"{(barTop == listTop ? "PASS" : "FAIL")} 松手后滚动条与列表一致：bar={barTop} list={listTop}");
                // 60fps 一帧 16.6ms，单步低于这个数拖动就跟得动
                var perStep = watch.ElapsedMilliseconds / (double)steps;
                Console.WriteLine($"{(perStep < 16.6 ? "PASS" : "FAIL")} 整段拖动耗时 " +
                                  $"{watch.ElapsedMilliseconds} ms，平均 {perStep:0.00} ms/步（60fps 预算 16.6）");
                form.Close();
            };
            settle.Start();
        };
        Application.Run(form);
    }

    private static IntPtr MakeLParam(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));

    /// <summary>开发期核对曲库滚动：滚动前后各抓一次真实屏幕，人眼对比行背景是否错位。</summary>
    private static void RunScrollShot(string dir)
    {
        var form = new MainForm();
        form.Shown += (_, _) =>
        {
            SetForegroundWindow(form.Handle);
            var settle = new System.Windows.Forms.Timer { Interval = 1400 };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                Directory.CreateDirectory(dir);
                // 曲库列表是自绘控件，DrawToBitmap 能忠实反映 OnPaint，
                // 比抓屏可靠（这个环境里浏览器经常抢前台，抓屏会抓到浏览器）
                form.CaptureTo(System.IO.Path.Combine(dir, "scroll_before.png"));
                form.SetLibraryTopIndex(14);
                form.CaptureTo(System.IO.Path.Combine(dir, "scroll_immediate.png"));
                var after = new System.Windows.Forms.Timer { Interval = 700 };
                after.Tick += (_, _) =>
                {
                    after.Stop();
                    form.CaptureTo(System.IO.Path.Combine(dir, "scroll_after.png"));
                    form.Close();
                };
                after.Start();
            };
            settle.Start();
        };
        Application.Run(form);
    }

    /// <summary>
    /// 开发期核对界面布局：把主窗体存成 PNG 后退出。
    /// realScreen=true 走 GDI 抓屏，能反映原生控件的实际绘制与遮挡；
    /// false 走 DrawToBitmap，按控件顺序重绘，保存速度快但看不出遮挡。
    /// </summary>
    private static void RunScreenshot(string path, bool realScreen, string? search = null,
        bool favoritesOnly = false, int? width = null, int? height = null)
    {
        var form = new MainForm();
        if (width is > 0 && height is > 0)
        {
            // 窗口没有系统标题栏，外框尺寸等于客户区尺寸，直接给外框
            form.Size = new Size(width.Value, height.Value);
        }
        form.Shown += (_, _) =>
        {
            if (realScreen)
            {
                SetForegroundWindow(form.Handle);
            }
            if (!string.IsNullOrEmpty(search))
            {
                form.SetSearchText(search);
            }
            if (favoritesOnly)
            {
                form.SetFavoritesFilter(true);
            }

            var timer = new System.Windows.Forms.Timer { Interval = realScreen ? 1400 : 1200 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    if (realScreen) form.CaptureScreen(path);
                    else form.CaptureTo(path);
                }
                finally
                {
                    form.Close();
                }
            };
            timer.Start();
        };
        Application.Run(form);
    }
}
