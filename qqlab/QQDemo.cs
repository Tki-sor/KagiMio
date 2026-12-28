using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FieldObserver
{
    // Strictly local process identity. Never inspects or targets any other process.
    internal sealed class Identity : IDisposable
    {
        public readonly Process Process = System.Diagnostics.Process.GetCurrentProcess();
        public bool Live { get { return !Process.HasExited; } }
        public bool SameFamily(Identity other) { return ReferenceEquals(this, other); }
        public void Dispose() { Process.Dispose(); }
    }

    internal static class QQDemoProgram
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool english = false;
            bool dark = false;
            if (args != null) {
                for (int i = 0; i < args.Length; i++) {
                    string arg = args[i];
                    if (String.Equals(arg, "--en", StringComparison.Ordinal)) {
                        english = true;
                    } else if (String.Equals(arg, "--dark", StringComparison.Ordinal)) {
                        dark = true;
                    } else {
                        return 2;
                    }
                }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            var window = new DemoLoginWindow(english, dark);
            app.MainWindow = window;
            return app.Run(window);
        }
    }

    internal enum DemoMode
    {
        L2Autofill,
        L4ProtectedAssist
    }

    internal sealed class DemoPalette
    {
        public Brush WindowBg;
        public Brush CardBg;
        public Brush CardBorder;
        public Brush SubCardBg;
        public Brush SubCardBorder;
        public Brush PillBg;
        public Brush PillBorder;
        public Brush PillFg;
        public Brush TextPrimary;
        public Brush TextSecondary;
        public Brush TextMuted;
        public Brush InputBg;
        public Brush InputBorder;
        public Brush InputBorderFocus;
        public Brush ButtonBg;
        public Brush ButtonBorder;
        public Brush ButtonFg;
        public Brush ButtonHoverBg;
        public Brush AccentBg;
        public Brush AccentBorder;
        public Brush AccentFg;
        public Brush DisabledBg;
        public Brush DisabledBorder;
        public Brush DisabledFg;
        public Brush SuccessBg;
        public Brush SuccessBorder;
        public Brush SuccessFg;
        public Brush WarnBg;
        public Brush WarnBorder;
        public Brush WarnFg;
        public Brush PickerBg;
        public Brush PickerBorder;
        public Brush PickerHoverBg;
        public Brush PickerPressBg;
        public Brush PickerIcon;
        public Color PickerShadow;
        public uint EditBgColorRef;
        public uint EditFgColorRef;

        private static SolidColorBrush Solid(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        private static uint ColorRef(byte r, byte g, byte b)
        {
            return (uint)(r | (g << 8) | (b << 16));
        }

        public static DemoPalette Load(bool dark)
        {
            if (dark) {
                var bg = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#111623"),
                    (Color)ColorConverter.ConvertFromString("#171D2F"),
                    new Point(0, 0), new Point(1, 1));
                bg.Freeze();
                return new DemoPalette {
                    WindowBg = bg,
                    CardBg = Solid("#1C2236"),
                    CardBorder = Solid("#2E3856"),
                    SubCardBg = Solid("#171C2D"),
                    SubCardBorder = Solid("#28314C"),
                    PillBg = Solid("#252E4D"),
                    PillBorder = Solid("#3B4A78"),
                    PillFg = Solid("#B4C6FF"),
                    TextPrimary = Solid("#EEF3FC"),
                    TextSecondary = Solid("#A5B6CF"),
                    TextMuted = Solid("#7F92B0"),
                    InputBg = Solid("#131827"),
                    InputBorder = Solid("#344162"),
                    InputBorderFocus = Solid("#7C9BFF"),
                    ButtonBg = Solid("#222940"),
                    ButtonBorder = Solid("#364264"),
                    ButtonFg = Solid("#E5ECF8"),
                    ButtonHoverBg = Solid("#2A3350"),
                    AccentBg = Solid("#364B9E"),
                    AccentBorder = Solid("#5670D8"),
                    AccentFg = Solid("#F3F6FF"),
                    DisabledBg = Solid("#1D2234"),
                    DisabledBorder = Solid("#2C344D"),
                    DisabledFg = Solid("#6F7F9B"),
                    SuccessBg = Solid("#122B23"),
                    SuccessBorder = Solid("#25604A"),
                    SuccessFg = Solid("#7CE8BE"),
                    WarnBg = Solid("#251F42"),
                    WarnBorder = Solid("#4A3F82"),
                    WarnFg = Solid("#CAB8FF"),
                    PickerBg = Solid("#1B2134"),
                    PickerBorder = Solid("#344166"),
                    PickerHoverBg = Solid("#263152"),
                    PickerPressBg = Solid("#2E3C66"),
                    PickerIcon = Solid("#9AB0D4"),
                    PickerShadow = Color.FromRgb(4, 8, 20),
                    EditBgColorRef = ColorRef(0x13, 0x18, 0x27),
                    EditFgColorRef = ColorRef(0xEE, 0xF3, 0xFC)
                };
            }

            var lightBg = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString("#F6F9FD"),
                (Color)ColorConverter.ConvertFromString("#EDF2FB"),
                new Point(0, 0), new Point(1, 1));
            lightBg.Freeze();
            return new DemoPalette {
                WindowBg = lightBg,
                CardBg = Solid("#FBFDFF"),
                CardBorder = Solid("#D6E1F0"),
                SubCardBg = Solid("#F4F7FC"),
                SubCardBorder = Solid("#DCE5F3"),
                PillBg = Solid("#EDF1FF"),
                PillBorder = Solid("#CCD8FA"),
                PillFg = Solid("#4659C8"),
                TextPrimary = Solid("#18273E"),
                TextSecondary = Solid("#52657E"),
                TextMuted = Solid("#6E819A"),
                InputBg = Solid("#FFFFFF"),
                InputBorder = Solid("#CBD8EB"),
                InputBorderFocus = Solid("#5A78F0"),
                ButtonBg = Solid("#F3F7FD"),
                ButtonBorder = Solid("#CCD9EC"),
                ButtonFg = Solid("#243854"),
                ButtonHoverBg = Solid("#E8F0FC"),
                AccentBg = Solid("#E8EEFF"),
                AccentBorder = Solid("#8FA6F6"),
                AccentFg = Solid("#2F48B8"),
                DisabledBg = Solid("#EEF3F9"),
                DisabledBorder = Solid("#D7E1EE"),
                DisabledFg = Solid("#899AB0"),
                SuccessBg = Solid("#ECFDF4"),
                SuccessBorder = Solid("#A9E8C6"),
                SuccessFg = Solid("#0B7247"),
                WarnBg = Solid("#F3F0FF"),
                WarnBorder = Solid("#D4C7FB"),
                WarnFg = Solid("#553BC8"),
                PickerBg = Solid("#FBFDFF"),
                PickerBorder = Solid("#D4DFEE"),
                PickerHoverBg = Solid("#E7F0FF"),
                PickerPressBg = Solid("#D8E7FF"),
                PickerIcon = Solid("#54677F"),
                PickerShadow = Color.FromRgb(41, 64, 116),
                EditBgColorRef = ColorRef(0xFF, 0xFF, 0xFF),
                EditFgColorRef = ColorRef(0x18, 0x27, 0x3E)
            };
        }
    }

    // Exposes ControlType.Document in UIA so ProbeReader.ReadDeepUia genuinely
    // observes DocumentCount == 1 matching QQ 9.9.37's Electron login document.
    internal sealed class DemoDocumentHost : ContentControl
    {
        private sealed class HostPeer : FrameworkElementAutomationPeer
        {
            public HostPeer(DemoDocumentHost owner) : base(owner) { }
            protected override AutomationControlType GetAutomationControlTypeCore()
            {
                return AutomationControlType.Document;
            }
            protected override bool IsOffscreenCore() { return false; }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new HostPeer(this);
        }
    }

    // Native compact single-row non-activating picker popup ("A · 原生紧凑").
    // Never activates, never steals focus, and holds display labels only.
    internal sealed class CompactPickerWindow : Window
    {
        private const int GwlExStyle = -20;
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;
        private const int WmMouseActivate = 0x0021;
        private const int MaNoActivate = 3;
        private const uint SwpNoSize = 0x0001u;
        private const uint SwpNoZOrder = 0x0004u;
        private const uint SwpNoActivate = 0x0010u;

        private const int HeaderHeight = 34;
        private const int RowHeight = 40;
        private const int Shadow = 10;

        private int presentation;
        private DemoPalette palette;
        private ControlTemplate buttonTemplate;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public NativeRect Bounds, Work; public uint Flags; }

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref NativeRect rect, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y,
                                                                         int width, int height, uint flags);

        public CompactPickerWindow(DemoPalette initialPalette)
        {
            palette = initialPalette;
            Title = "KagiMio · Native Compact Picker";
            AutomationProperties.SetAutomationId(this, "MioCompactPicker");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Topmost = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            buttonTemplate = CreateButtonTemplate(palette);

            SourceInitialized += delegate {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(hwnd).AddHook(DoNotStealFocus);
                SetWindowLong(hwnd, GwlExStyle, GetWindowLong(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow);
            };
            IsVisibleChanged += delegate { if (!IsVisible) presentation++; };
        }

        public void SetPalette(DemoPalette next)
        {
            palette = next;
            buttonTemplate = CreateButtonTemplate(palette);
        }

        private static IntPtr DoNotStealFocus(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WmMouseActivate) return IntPtr.Zero;
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        public void Present(AnchorRect anchor, string modeTag, string closeLabel,
                            string[] names, string[] logins, bool l4Mode,
                            Action<int> choose, Action dismiss)
        {
            int token = ++presentation;
            if (!anchor.IsValid || names == null || logins == null ||
                names.Length == 0 || names.Length != logins.Length ||
                choose == null || dismiss == null) {
                Hide();
                return;
            }

            var nativeAnchor = new NativeRect {
                Left = anchor.Left, Top = anchor.Top, Right = anchor.Right, Bottom = anchor.Bottom
            };
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr monitor = MonitorFromRect(ref nativeAnchor, 0);
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) {
                Hide();
                return;
            }

            Content = BuildCard(modeTag, closeLabel, names, logins, l4Mode, choose, dismiss, token);
            IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (!Place(hwnd, nativeAnchor, info.Work, names.Length)) { Hide(); return; }
            if (!IsVisible) Show();
            if (!Place(hwnd, nativeAnchor, info.Work, names.Length)) Hide();
        }

        private bool Place(IntPtr hwnd, NativeRect field, NativeRect work, int count)
        {
            HwndSource src = HwndSource.FromHwnd(hwnd);
            double scale = (src != null && src.CompositionTarget != null)
                ? src.CompositionTarget.TransformToDevice.M11 : 1.0;
            if (scale <= 0.1) scale = 1.0;

            int gap = (int)Math.Ceiling(6 * scale);
            int below = work.Bottom - field.Bottom - gap;
            int above = field.Top - work.Top - gap;
            double cardWidth = Math.Min((work.Right - work.Left) / scale - 2 * Shadow,
                                        Math.Max(316, Math.Min(396, (field.Right - field.Left) / scale + 20)));
            double desired = HeaderHeight + 8 + RowHeight * Math.Min(count, 6);
            bool flip = below < (desired + Shadow) * scale && above > below;
            double cardHeight = Math.Min(desired, Math.Floor((flip ? above : below) / scale) - Shadow);
            if (cardWidth < 240 || cardHeight < HeaderHeight + RowHeight + 8) return false;

            Width = cardWidth + 2 * Shadow;
            Height = cardHeight + 2 * Shadow;
            int inset = (int)Math.Round(Shadow * scale);
            int x = Math.Max(work.Left, Math.Min(field.Left - inset, work.Right - (int)Math.Ceiling(Width * scale)));
            int y = flip
                ? field.Top - gap - (int)Math.Ceiling(Height * scale) + inset
                : field.Bottom + gap - inset;
            return SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
        }

        private Border BuildCard(string modeTag, string closeLabel, string[] names, string[] logins,
                                 bool l4Mode, Action<int> choose, Action dismiss, int token)
        {
            var content = new DockPanel { Margin = new Thickness(6, 2, 6, 6) };
            var header = new DockPanel { Height = HeaderHeight, Margin = new Thickness(8, 0, 2, 0) };
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);

            var close = MakeButton("MioCompactDismiss", closeLabel, token, dismiss);
            close.Width = 26;
            close.Height = 26;
            close.Content = DrawIcon("M1,1 L9,9 M9,1 L1,9", palette.PickerIcon, 1.5);
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);

            var key = DrawIcon("M6,7 A3.5,3.5 0 1 1 7.4,5.7 L13,11.3 L11.3,13 L9.7,11.4 L8.8,12.3 L7.9,11.4 L8.8,10.5 Z",
                               l4Mode ? palette.WarnFg : palette.PillFg, 1.3);
            key.Margin = new Thickness(0, 0, 8, 0);
            header.Children.Add(key);

            var pill = new Border {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = l4Mode ? palette.WarnBorder : palette.PillBorder,
                Background = l4Mode ? palette.WarnBg : palette.PillBg,
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock {
                    Text = modeTag,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = l4Mode ? palette.WarnFg : palette.PillFg,
                    TextTrimming = TextTrimming.CharacterEllipsis
                }
            };
            header.Children.Add(pill);

            var items = new StackPanel();
            for (int i = 0; i < names.Length; i++) {
                int index = i;
                var item = MakeButton("MioCompactPick" + i, names[i] + " " + logins[i], token,
                                      delegate { choose(index); });
                item.Height = RowHeight;
                item.Content = BuildAccountRow(names[i], logins[i], l4Mode);
                items.Children.Add(item);
            }
            content.Children.Add(items);

            return new Border {
                Margin = new Thickness(Shadow),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = palette.PickerBorder,
                Background = palette.PickerBg,
                Effect = new DropShadowEffect {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Direction = 270,
                    Color = palette.PickerShadow,
                    Opacity = 0.22
                },
                Child = content
            };
        }

        private DockPanel BuildAccountRow(string name, string login, bool l4Mode)
        {
            var row = new DockPanel { Margin = new Thickness(10, 0, 12, 0) };
            var rightIcon = l4Mode
                ? DrawIcon("M3,3 H9 V10 H3 Z M1,1 H7 V2", palette.WarnFg, 1.25)
                : DrawIcon("M1,1 L5,5 L1,9", palette.PickerIcon, 1.35);
            DockPanel.SetDock(rightIcon, Dock.Right);
            row.Children.Add(rightIcon);

            var badge = new Border {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = palette.PillBg,
                BorderBrush = palette.PillBorder,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock {
                    Text = name.Length > 0 ? name.Substring(0, 1) : "?",
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = palette.PillFg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            row.Children.Add(badge);

            var alias = new TextBlock {
                Text = name,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = palette.TextPrimary,
                Width = 56,
                Margin = new Thickness(0, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(alias);

            var account = new TextBlock {
                Text = login,
                FontSize = 12.5,
                Foreground = palette.TextSecondary,
                Margin = new Thickness(0, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(account);
            return row;
        }

        private Button MakeButton(string id, string label, int token, Action action)
        {
            var button = new Button {
                Focusable = false,
                IsTabStop = false,
                Cursor = Cursors.Hand,
                Template = buttonTemplate
            };
            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, label);
            button.Click += delegate {
                if (!IsVisible || token != presentation) return;
                presentation++;
                action();
            };
            return button;
        }

        private static ControlTemplate CreateButtonTemplate(DemoPalette pal)
        {
            var frame = new FrameworkElementFactory(typeof(Border), "Frame");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, pal.PickerHoverBg, "Frame"));
            template.Triggers.Add(hover);
            var down = new Trigger { Property = Button.IsPressedProperty, Value = true };
            down.Setters.Add(new Setter(Border.BackgroundProperty, pal.PickerPressBg, "Frame"));
            template.Triggers.Add(down);
            return template;
        }

        private static Path DrawIcon(string path, Brush stroke, double thickness)
        {
            return new Path {
                Data = Geometry.Parse(path),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
    }

    internal sealed class DemoLoginWindow : Window
    {
        private const uint WsVisible = 0x10000000u;
        private const uint WsChild = 0x40000000u;
        private const uint WsPopup = 0x80000000u;
        private const uint EsMultiline = 0x0004u;
        private const uint EsPassword = 0x0020u;
        private const uint EsAutoHScroll = 0x0080u;
        private const uint EsReadOnly = 0x0800u;
        private const int GwlStyle = -16;
        private const uint GaParent = 1u;
        private const uint GaRoot = 2u;

        private const uint WmSetText = 0x000Cu;
        private const uint WmGetText = 0x000Du;
        private const uint WmGetTextLength = 0x000Eu;
        private const uint WmSetFont = 0x0030u;
        private const int WmCommand = 0x0111;
        private const int WmCtlColorEdit = 0x0133;
        private const int WmDpiChanged = 0x02E0;
        private const int EnChange = 0x0300;
        private const int EnSetFocus = 0x0100;
        private const int EnKillFocus = 0x0200;

        private const uint SmtoAbortIfHung = 0x0002u;
        private const uint SwpNoZOrder = 0x0004u;
        private const uint SwpNoActivate = 0x0010u;
        private const int SwHide = 0;
        private const int SwShowNoActivate = 4;
        private const int TransparentBk = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, Menu, Move, Caret;
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(uint extended, string cls, string title, uint style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after,
            int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmdShow);
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref WinPoint pt);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint mode);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr hwnd, StringBuilder buffer, int maxCount);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint msg, IntPtr wParam, string lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation,
            int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision,
            uint clipPrecision, uint quality, uint pitchAndFamily, string faceName);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateSolidBrush(uint colorRef);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern uint SetTextColor(IntPtr hdc, uint colorRef);
        [DllImport("gdi32.dll")] private static extern uint SetBkColor(IntPtr hdc, uint colorRef);
        [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);

        private sealed class FictionalAccount
        {
            public string Id;
            public string NameZh;
            public string NameEn;
            public string Login;
            public string Masked;
            public string Secret;
        }

        private static readonly FictionalAccount[] Accounts = new[] {
            new FictionalAccount {
                Id = "demo-mio", NameZh = "钥宫澪", NameEn = "Mio",
                Login = "mio@kagimio.test", Masked = "m***@kagimio.test", Secret = "Mio-Demo#2026"
            },
            new FictionalAccount {
                Id = "demo-sora", NameZh = "星野空", NameEn = "Sora",
                Login = "sora@kagimio.test", Masked = "s***@kagimio.test", Secret = "Sora-Demo#99"
            },
            new FictionalAccount {
                Id = "demo-rin", NameZh = "白川凛", NameEn = "Rin",
                Login = "rin@kagimio.test", Masked = "r***@kagimio.test", Secret = "Rin-Demo#77"
            }
        };

        private bool english;
        private bool dark;
        private DemoPalette palette;
        private volatile DemoMode mode = DemoMode.L2Autofill;
        private volatile bool mainWindowDecoy;
        private volatile bool closing;

        private readonly Identity selfIdentity = new Identity();
        private readonly int selfPid;
        private IntPtr rootHwnd;
        private uint rootThread;
        private IntPtr editHwnd;
        private IntPtr editFont;
        private IntPtr editBrush;
        private bool passwordFocusedVisual;

        private CompactPickerWindow picker;
        private Thread observerThread;
        private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);
        private PairedFieldKind dismissedField = PairedFieldKind.None;
        private PairedFieldKind lastObservedField = PairedFieldKind.None;
        private FourLayerAssessment latestBaseAssessment;
        private PairedFormAssessment latestPairedAssessment;
        private AnchorRect latestAnchor;
        private readonly object stateLock = new object();

        // L4 protected clipboard assist state
        private readonly Win32ProtectedClipboardSink clipboardSink = new Win32ProtectedClipboardSink();
        private L4AssistSession activeL4Session;
        private DispatcherTimer l4Timer;
        private int l4SecondsLeft;

        // UI controls
        private Border outerContainer;
        private Border badgePill;
        private TextBlock badgeText;
        private Button themeToggleBtn;
        private Button langToggleBtn;
        private TextBlock headerTitle;
        private TextBlock headerSubtitle;
        private Border loginCard;
        private TextBlock accountLabel;
        private TextBox accountBox;
        private StackPanel passwordSection;
        private TextBlock passwordLabel;
        private Border passwordFrame;
        private Border matchBadge;
        private TextBlock matchBadgeText;
        private TextBlock observerLine;
        private Border l4Banner;
        private TextBlock l4BannerText;
        private Button l4ClearNowBtn;
        private Button clearBtn;
        private Button submitBtn;
        private TextBlock noAutoSubmitNote;

        private Border playgroundCard;
        private TextBlock modeHeader;
        private Button modeL2Btn;
        private Button modeL4Btn;
        private TextBlock modeHint;
        private CheckBox mainWindowCheck;
        private GroupBox optionDecoyGroup;
        private RadioButton decoyAutoLogin;
        private RadioButton decoyRememberPwd;
        private TextBlock decoyHint;

        private string T(string zh, string en) { return english ? en : zh; }

        public DemoLoginWindow(bool startEnglish, bool startDark)
        {
            english = startEnglish;
            dark = startDark;
            palette = DemoPalette.Load(dark);
            selfPid = selfIdentity.Process.Id;

            Width = 448;
            ResizeMode = ResizeMode.CanMinimize;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            BuildUi();
            ApplyThemeAndCopy();

            picker = new CompactPickerWindow(palette);

            l4Timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            l4Timer.Tick += OnL4TimerTick;

            SourceInitialized += OnWindowSourceInitialized;
            Loaded += delegate {
                SyncNativeEditBounds();
                UpdateMatchBadge();
            };
            LayoutUpdated += delegate { SyncNativeEditBounds(); };
            LocationChanged += delegate {
                SyncNativeEditBounds();
                if (picker != null && picker.IsVisible) picker.Hide();
            };
            SizeChanged += delegate { SyncNativeEditBounds(); };
            Deactivated += delegate {
                // Only hide when focus actually leaves both our root and reparented edit.
                IntPtr fg = GetForegroundWindow();
                if (fg != rootHwnd && fg != editHwnd && picker != null && picker.IsVisible) {
                    picker.Hide();
                }
            };
            Closing += OnWindowClosing;
        }

        private void BuildUi()
        {
            var rootStack = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };

            // Top bar: badge + theme/language toggles
            var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var toggles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(toggles, Dock.Right);

            themeToggleBtn = MakeSmallButton(delegate {
                dark = !dark;
                palette = DemoPalette.Load(dark);
                if (picker != null) picker.SetPalette(palette);
                RebuildEditBrush();
                ApplyThemeAndCopy();
            });
            themeToggleBtn.Margin = new Thickness(0, 0, 6, 0);
            toggles.Children.Add(themeToggleBtn);

            langToggleBtn = MakeSmallButton(delegate {
                english = !english;
                ApplyThemeAndCopy();
            });
            toggles.Children.Add(langToggleBtn);
            topBar.Children.Add(toggles);

            badgeText = new TextBlock { FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            badgePill = new Border {
                CornerRadius = new CornerRadius(11),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 3, 10, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = badgeText
            };
            topBar.Children.Add(badgePill);
            rootStack.Children.Add(topBar);

            // Header title & subtitle
            headerTitle = new TextBlock {
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 3)
            };
            headerSubtitle = new TextBlock {
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            };
            rootStack.Children.Add(headerTitle);
            rootStack.Children.Add(headerSubtitle);

            // Login Card inside DemoDocumentHost (ControlType.Document -> DocumentCount == 1)
            var cardContent = new StackPanel();

            accountLabel = new TextBlock {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 5)
            };
            accountBox = new TextBox {
                Height = 36,
                FontSize = 13.5,
                Padding = new Thickness(10, 6, 10, 6),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1.2),
                Margin = new Thickness(0, 0, 0, 12)
            };
            AutomationProperties.SetAutomationId(accountBox, "DemoAccountBox");
            accountBox.TextChanged += delegate { UpdateMatchBadge(); };
            accountBox.GotKeyboardFocus += delegate { accountBox.BorderBrush = palette.InputBorderFocus; };
            accountBox.LostKeyboardFocus += delegate { accountBox.BorderBrush = palette.InputBorder; };
            cardContent.Children.Add(accountLabel);
            cardContent.Children.Add(accountBox);

            // Password section (reparented Win32 Edit hosted visually in sleek rounded Border)
            passwordSection = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            passwordLabel = new TextBlock {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 5)
            };
            passwordFrame = new Border {
                Height = 36,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1.2),
                Cursor = Cursors.IBeam
            };
            passwordFrame.MouseLeftButtonDown += delegate {
                if (!mainWindowDecoy && editHwnd != IntPtr.Zero && IsWindow(editHwnd)) {
                    Keyboard.ClearFocus();
                    SetFocus(editHwnd);
                }
            };
            passwordSection.Children.Add(passwordLabel);
            passwordSection.Children.Add(passwordFrame);
            cardContent.Children.Add(passwordSection);

            // Match Verification Badge
            matchBadgeText = new TextBlock {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            matchBadge = new Border {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = matchBadgeText
            };
            cardContent.Children.Add(matchBadge);

            // Live observer summary (strictly non-content, no HWNDs/PIDs/coords)
            observerLine = new TextBlock {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(2, 0, 2, 10)
            };
            cardContent.Children.Add(observerLine);

            // L4 protected clipboard countdown banner (hidden until active)
            var l4Dock = new DockPanel();
            l4ClearNowBtn = MakeSmallButton(delegate { ClearL4ClipboardNow(true); });
            DockPanel.SetDock(l4ClearNowBtn, Dock.Right);
            l4ClearNowBtn.Margin = new Thickness(8, 0, 0, 0);
            l4Dock.Children.Add(l4ClearNowBtn);
            l4BannerText = new TextBlock {
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            l4Dock.Children.Add(l4BannerText);
            l4Banner = new Border {
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 10),
                Visibility = Visibility.Collapsed,
                Child = l4Dock
            };
            cardContent.Children.Add(l4Banner);

            // Action row: Clear & Disabled Fake Submit
            var actions = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });

            clearBtn = new Button {
                Height = 34,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1)
            };
            clearBtn.Click += delegate { ClearFields(); };
            Grid.SetColumn(clearBtn, 0);
            actions.Children.Add(clearBtn);

            submitBtn = new Button {
                Height = 34,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                IsEnabled = false,
                BorderThickness = new Thickness(1)
            };
            Grid.SetColumn(submitBtn, 2);
            actions.Children.Add(submitBtn);
            cardContent.Children.Add(actions);

            noAutoSubmitNote = new TextBlock {
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0)
            };
            cardContent.Children.Add(noAutoSubmitNote);

            var docHost = new DemoDocumentHost { Content = cardContent };
            loginCard = new Border {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 0, 12),
                Child = docHost
            };
            rootStack.Children.Add(loginCard);

            // Bottom Playground: Mode toggle + Anti-False-Positive Decoys
            var pgStack = new StackPanel();

            modeHeader = new TextBlock {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6)
            };
            pgStack.Children.Add(modeHeader);

            var modeGrid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            modeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            modeL2Btn = new Button {
                Height = 30,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1)
            };
            modeL2Btn.Click += delegate {
                mode = DemoMode.L2Autofill;
                dismissedField = PairedFieldKind.None;
                ApplyThemeAndCopy();
            };
            Grid.SetColumn(modeL2Btn, 0);
            modeGrid.Children.Add(modeL2Btn);

            modeL4Btn = new Button {
                Height = 30,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1)
            };
            modeL4Btn.Click += delegate {
                mode = DemoMode.L4ProtectedAssist;
                dismissedField = PairedFieldKind.None;
                ApplyThemeAndCopy();
            };
            Grid.SetColumn(modeL4Btn, 2);
            modeGrid.Children.Add(modeL4Btn);
            pgStack.Children.Add(modeGrid);

            modeHint = new TextBlock {
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            pgStack.Children.Add(modeHint);

            // Decoy 1: Main window / chat search toggle (hides reparented Edit)
            mainWindowCheck = new CheckBox {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            };
            mainWindowCheck.Checked += delegate { SetMainWindowDecoy(true); };
            mainWindowCheck.Unchecked += delegate { SetMainWindowDecoy(false); };
            pgStack.Children.Add(mainWindowCheck);

            // Decoy 2: Focusable Option Group with RadioButtons
            var radioPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 4, 4, 2) };
            decoyAutoLogin = new RadioButton { GroupName = "DemoDecoyOpts", Margin = new Thickness(0, 0, 18, 0), FontSize = 12 };
            decoyRememberPwd = new RadioButton { GroupName = "DemoDecoyOpts", IsChecked = true, FontSize = 12 };
            radioPanel.Children.Add(decoyAutoLogin);
            radioPanel.Children.Add(decoyRememberPwd);

            optionDecoyGroup = new GroupBox {
                Focusable = true,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 4),
                Content = radioPanel
            };
            optionDecoyGroup.MouseLeftButtonDown += delegate { optionDecoyGroup.Focus(); };
            pgStack.Children.Add(optionDecoyGroup);

            decoyHint = new TextBlock { FontSize = 11, TextWrapping = TextWrapping.Wrap };
            pgStack.Children.Add(decoyHint);

            playgroundCard = new Border {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 12),
                Child = pgStack
            };
            rootStack.Children.Add(playgroundCard);

            outerContainer = new Border { Child = rootStack };
            Content = outerContainer;
        }

        private static Button MakeSmallButton(Action onClick)
        {
            var btn = new Button {
                Height = 24,
                Padding = new Thickness(9, 0, 9, 0),
                FontSize = 11.5,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                Focusable = false
            };
            btn.Click += delegate { onClick(); };
            return btn;
        }

        private void OnWindowSourceInitialized(object sender, EventArgs e)
        {
            rootHwnd = new WindowInteropHelper(this).Handle;
            int pid;
            rootThread = GetWindowThreadProcessId(rootHwnd, out pid);
            HwndSource src = HwndSource.FromHwnd(rootHwnd);
            if (src != null) src.AddHook(WndProc);

            CreateReparentedPasswordEdit();
            StartObserverThread();
        }

        private void CreateReparentedPasswordEdit()
        {
            if (rootHwnd == IntPtr.Zero || editHwnd != IntPtr.Zero) return;

            // Exact QQ 9.9.37.54395 Win32 topology:
            // WS_CHILD=0, WS_POPUP=0, HasOwner=1 (owner=rootHwnd), then SetParent(editHwnd, rootHwnd) -> GAParent==Root.
            editHwnd = CreateWindowExW(
                0u,
                "EDIT",
                "",
                WsVisible | EsPassword | EsAutoHScroll,
                0, 0, 120, 22,
                rootHwnd,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);

            if (editHwnd == IntPtr.Zero) return;
            SetParent(editHwnd, rootHwnd);
            RebuildEditFont();
            RebuildEditBrush();
            SyncNativeEditBounds();
        }

        private void RebuildEditFont()
        {
            if (editHwnd == IntPtr.Zero || !IsWindow(editHwnd)) return;
            double scale = 1.0;
            PresentationSource ps = PresentationSource.FromVisual(this);
            if (ps != null && ps.CompositionTarget != null) {
                scale = ps.CompositionTarget.TransformToDevice.M22;
                if (scale <= 0.1) scale = 1.0;
            }
            int heightPx = -(int)Math.Round(13.5 * scale);
            IntPtr nextFont = CreateFontW(
                heightPx, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0,
                english ? "Segoe UI" : "Microsoft YaHei UI");
            if (nextFont != IntPtr.Zero) {
                SendMessageW(editHwnd, WmSetFont, nextFont, new IntPtr(1));
                if (editFont != IntPtr.Zero) DeleteObject(editFont);
                editFont = nextFont;
            }
        }

        private void RebuildEditBrush()
        {
            IntPtr nextBrush = CreateSolidBrush(palette.EditBgColorRef);
            if (nextBrush != IntPtr.Zero) {
                if (editBrush != IntPtr.Zero) DeleteObject(editBrush);
                editBrush = nextBrush;
            }
            if (editHwnd != IntPtr.Zero && IsWindow(editHwnd)) {
                InvalidateRect(editHwnd, IntPtr.Zero, true);
            }
        }

        private void SyncNativeEditBounds()
        {
            if (editHwnd == IntPtr.Zero || rootHwnd == IntPtr.Zero || !IsWindow(editHwnd)) return;
            if (mainWindowDecoy || !IsVisible || passwordFrame.ActualWidth < 20 || passwordFrame.ActualHeight < 12) {
                ShowWindow(editHwnd, SwHide);
                return;
            }
            try {
                Point tl = passwordFrame.PointToScreen(new Point(10, 7));
                Point br = passwordFrame.PointToScreen(new Point(
                    Math.Max(12, passwordFrame.ActualWidth - 10),
                    Math.Max(10, passwordFrame.ActualHeight - 6)));
                var p1 = new WinPoint { X = (int)Math.Round(tl.X), Y = (int)Math.Round(tl.Y) };
                var p2 = new WinPoint { X = (int)Math.Round(br.X), Y = (int)Math.Round(br.Y) };
                ScreenToClient(rootHwnd, ref p1);
                ScreenToClient(rootHwnd, ref p2);
                int w = Math.Max(16, p2.X - p1.X);
                int h = Math.Max(16, p2.Y - p1.Y);
                ShowWindow(editHwnd, SwShowNoActivate);
                SetWindowPos(editHwnd, IntPtr.Zero, p1.X, p1.Y, w, h, SwpNoZOrder | SwpNoActivate);
            } catch (Exception) {
                // Visual not connected yet during teardown.
            }
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmCtlColorEdit && editHwnd != IntPtr.Zero && lParam == editHwnd) {
                SetTextColor(wParam, palette.EditFgColorRef);
                SetBkColor(wParam, palette.EditBgColorRef);
                SetBkMode(wParam, TransparentBk);
                if (editBrush != IntPtr.Zero) {
                    handled = true;
                    return editBrush;
                }
            } else if (msg == WmCommand && editHwnd != IntPtr.Zero && lParam == editHwnd) {
                int code = (int)((wParam.ToInt64() >> 16) & 0xFFFF);
                if (code == EnChange) {
                    UpdateMatchBadge();
                } else if (code == EnSetFocus) {
                    passwordFocusedVisual = true;
                    passwordFrame.BorderBrush = palette.InputBorderFocus;
                } else if (code == EnKillFocus) {
                    passwordFocusedVisual = false;
                    passwordFrame.BorderBrush = palette.InputBorder;
                }
            } else if (msg == WmDpiChanged) {
                Dispatcher.BeginInvoke(new Action(delegate {
                    RebuildEditFont();
                    SyncNativeEditBounds();
                }), DispatcherPriority.Loaded);
            }
            return IntPtr.Zero;
        }

        private void SetMainWindowDecoy(bool enabled)
        {
            mainWindowDecoy = enabled;
            dismissedField = PairedFieldKind.None;
            passwordSection.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
            if (editHwnd != IntPtr.Zero && IsWindow(editHwnd)) {
                ShowWindow(editHwnd, enabled ? SwHide : SwShowNoActivate);
            }
            if (enabled && picker != null && picker.IsVisible) {
                picker.Hide();
            }
            ApplyThemeAndCopy();
            Dispatcher.BeginInvoke(new Action(delegate {
                SyncNativeEditBounds();
                UpdateMatchBadge();
            }), DispatcherPriority.Loaded);
        }

        private void ClearFields()
        {
            accountBox.Clear();
            if (editHwnd != IntPtr.Zero && IsWindow(editHwnd)) {
                IntPtr res;
                SendMessageTimeoutW(editHwnd, WmSetText, IntPtr.Zero, "", SmtoAbortIfHung, 300u, out res);
            }
            if (picker != null && picker.IsVisible) picker.Hide();
            UpdateMatchBadge();
        }

        // Reads local demo editHwnd text ONLY inside the demo form for local match feedback,
        // compares char-by-char against fictional demo passwords, and zeroes the buffer immediately.
        private bool LocalReadPasswordMatch(out bool hasPassword, out int matchedPasswordIndex)
        {
            hasPassword = false;
            matchedPasswordIndex = -1;
            if (editHwnd == IntPtr.Zero || !IsWindow(editHwnd)) return false;

            int len = SendMessageW(editHwnd, WmGetTextLength, IntPtr.Zero, IntPtr.Zero).ToInt32();
            if (len <= 0) return true;
            if (len > 256) len = 256;
            hasPassword = true;

            char[] buf = new char[len + 1];
            GCHandle pin = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try {
                int copied = SendMessageW(editHwnd, WmGetText, new IntPtr(buf.Length), pin.AddrOfPinnedObject()).ToInt32();
                if (copied <= 0) {
                    hasPassword = false;
                    return true;
                }
                for (int i = 0; i < Accounts.Length; i++) {
                    string expected = Accounts[i].Secret;
                    if (copied != expected.Length) continue;
                    bool same = true;
                    for (int j = 0; j < copied; j++) {
                        if (buf[j] != expected[j]) { same = false; break; }
                    }
                    if (same) {
                        matchedPasswordIndex = i;
                        break;
                    }
                }
                return true;
            } finally {
                Array.Clear(buf, 0, buf.Length);
                pin.Free();
            }
        }

        private void UpdateMatchBadge()
        {
            if (mainWindowDecoy) {
                matchBadge.Background = palette.SubCardBg;
                matchBadge.BorderBrush = palette.SubCardBorder;
                matchBadgeText.Foreground = palette.TextSecondary;
                matchBadgeText.Text = T(
                    "反例模式：当前模拟聊天搜索页（无密码框），不应弹出填充浮窗",
                    "Decoy active: simulated chat/search page (no password box); picker stays hidden");
                return;
            }

            string user = accountBox.Text ?? "";
            bool hasUser = user.Length > 0;
            bool hasPwd;
            int pwdIndex;
            LocalReadPasswordMatch(out hasPwd, out pwdIndex);

            if (!hasUser && !hasPwd) {
                matchBadge.Background = palette.SubCardBg;
                matchBadge.BorderBrush = palette.SubCardBorder;
                matchBadgeText.Foreground = palette.TextMuted;
                matchBadgeText.Text = T("待填充 · 请点击账号框或密码框触发浮窗", "Ready to fill · Click account or password box");
                return;
            }

            int userIndex = -1;
            for (int i = 0; i < Accounts.Length; i++) {
                if (String.Equals(user, Accounts[i].Login, StringComparison.Ordinal)) {
                    userIndex = i;
                    break;
                }
            }

            if (hasUser && hasPwd && userIndex >= 0 && userIndex == pwdIndex) {
                string name = english ? Accounts[userIndex].NameEn : Accounts[userIndex].NameZh;
                matchBadge.Background = palette.SuccessBg;
                matchBadge.BorderBrush = palette.SuccessBorder;
                matchBadgeText.Foreground = palette.SuccessFg;
                matchBadgeText.Text = String.Format(
                    T("✓ 账号与密码均匹配：{0}（未自动提交）", "✓ Account & password matched: {0} (no auto-submit)"),
                    name);
                return;
            }

            if (!hasUser || !hasPwd) {
                matchBadge.Background = palette.PillBg;
                matchBadge.BorderBrush = palette.PillBorder;
                matchBadgeText.Foreground = palette.PillFg;
                matchBadgeText.Text = T("已填入一项（等待另一项）", "One field filled (waiting for the other)");
                return;
            }

            matchBadge.Background = palette.WarnBg;
            matchBadge.BorderBrush = palette.WarnBorder;
            matchBadgeText.Foreground = palette.WarnFg;
            matchBadgeText.Text = T("与虚构演示账号不匹配", "Does not match fictional demo accounts");
        }

        private void ApplyThemeAndCopy()
        {
            Title = T("KagiMio · QQ 9.9.37 同构仿真登录窗", "KagiMio · QQ 9.9.37 Isomorphic Login Demo");
            outerContainer.Background = palette.WindowBg;

            badgePill.Background = palette.PillBg;
            badgePill.BorderBrush = palette.PillBorder;
            badgeText.Foreground = palette.PillFg;
            badgeText.Text = T("QQ 9.9.37 同构演示 · 本地隔离", "QQ 9.9.37 Isomorphic · Local Only");

            StyleSmallButton(themeToggleBtn, dark ? T("浅色", "Light") : T("深色", "Dark"));
            StyleSmallButton(langToggleBtn, english ? "简中" : "EN");
            StyleSmallButton(l4ClearNowBtn, T("立即清空", "Clear Now"));

            headerTitle.Foreground = palette.TextPrimary;
            headerTitle.Text = T("KagiMio · QQ 9.9.37 同构仿真登录窗", "KagiMio · QQ 9.9.37 Isomorphic Login Demo");
            headerSubtitle.Foreground = palette.TextSecondary;
            headerSubtitle.Text = T("仅使用虚构账号 · 验证双字段配对与原生紧凑浮窗",
                                    "Fictional accounts only · Dual-field pairing & native compact picker");

            loginCard.Background = palette.CardBg;
            loginCard.BorderBrush = palette.CardBorder;

            accountLabel.Foreground = palette.TextPrimary;
            accountLabel.Text = mainWindowDecoy
                ? T("搜索联系人 / 聊天框（无密码框）", "Search contacts / chat box (no password box)")
                : T("账号（标准 UIA Edit）", "Account (Standard UIA Edit)");

            accountBox.Background = palette.InputBg;
            accountBox.Foreground = palette.TextPrimary;
            accountBox.CaretBrush = palette.TextPrimary;
            accountBox.BorderBrush = accountBox.IsKeyboardFocused ? palette.InputBorderFocus : palette.InputBorder;

            passwordLabel.Foreground = palette.TextPrimary;
            passwordLabel.Text = T("密码（QQ 同构重挂 Win32 Edit · ES_PASSWORD）",
                                   "Password (QQ-Isomorphic Reparented Win32 Edit · ES_PASSWORD)");
            passwordFrame.Background = palette.InputBg;
            passwordFrame.BorderBrush = passwordFocusedVisual ? palette.InputBorderFocus : palette.InputBorder;

            observerLine.Foreground = palette.TextMuted;

            l4Banner.Background = palette.WarnBg;
            l4Banner.BorderBrush = palette.WarnBorder;
            l4BannerText.Foreground = palette.WarnFg;

            clearBtn.Background = palette.ButtonBg;
            clearBtn.BorderBrush = palette.ButtonBorder;
            clearBtn.Foreground = palette.ButtonFg;
            clearBtn.Content = T("清空", "Clear");

            submitBtn.Background = palette.DisabledBg;
            submitBtn.BorderBrush = palette.DisabledBorder;
            submitBtn.Foreground = palette.DisabledFg;
            submitBtn.Content = T("登录（演示禁用提交）", "Sign in (Submit Disabled)");

            noAutoSubmitNote.Foreground = palette.TextMuted;
            noAutoSubmitNote.Text = T("安全边界：KagiMio 仅在本地演示窗内填充，永不自动提交表单",
                                      "Safety boundary: Local demo only — KagiMio never auto-submits forms");

            playgroundCard.Background = palette.SubCardBg;
            playgroundCard.BorderBrush = palette.SubCardBorder;

            modeHeader.Foreground = palette.TextPrimary;
            modeHeader.Text = T("填充模式与防误触反例演练", "Autofill Mode & Anti-False-Positive Playground");

            bool isL2 = (mode == DemoMode.L2Autofill);
            modeL2Btn.Content = T("L2 自动填充演示", "L2 Autofill Demo");
            modeL2Btn.Background = isL2 ? palette.AccentBg : palette.ButtonBg;
            modeL2Btn.BorderBrush = isL2 ? palette.AccentBorder : palette.ButtonBorder;
            modeL2Btn.Foreground = isL2 ? palette.AccentFg : palette.ButtonFg;

            modeL4Btn.Content = T("L4 受保护降级演示", "L4 Protected Assist");
            modeL4Btn.Background = !isL2 ? palette.WarnBg : palette.ButtonBg;
            modeL4Btn.BorderBrush = !isL2 ? palette.WarnBorder : palette.ButtonBorder;
            modeL4Btn.Foreground = !isL2 ? palette.WarnFg : palette.ButtonFg;

            modeHint.Foreground = palette.TextSecondary;
            modeHint.Text = isL2
                ? T("L2 模式：点击浮窗候选后先二次核验句柄与 ES_PASSWORD，再通过 WM_SETTEXT 写入本地密码框（零 SendInput、零剪贴板）。",
                    "L2 mode: re-verifies HWND & ES_PASSWORD, then fills via WM_SETTEXT (zero SendInput, zero clipboard).")
                : T("L4 模式：禁止自动写入密码框；点击候选后写入受保护剪贴板（排除历史与监控），手动 Ctrl+V 粘贴并于 15 秒后自动清空。",
                    "L4 mode: never writes password box; copies with monitor/history exclusion for manual Ctrl+V and 15s auto-clear.");

            mainWindowCheck.Foreground = palette.TextPrimary;
            mainWindowCheck.Content = T("模拟切换为「主界面 / 聊天搜索页」（隐藏密码框 · 反例）",
                                        "Simulate main chat/search view (hide password box · decoy)");

            optionDecoyGroup.Foreground = palette.TextPrimary;
            optionDecoyGroup.BorderBrush = palette.CardBorder;
            optionDecoyGroup.Header = T("模拟普通选项组（反例 · 点击不应弹窗）", "Ordinary option group (decoy · no popup)");
            decoyAutoLogin.Foreground = palette.TextSecondary;
            decoyAutoLogin.Content = T("自动登录", "Auto sign-in");
            decoyRememberPwd.Foreground = palette.TextSecondary;
            decoyRememberPwd.Content = T("记住密码", "Remember password");
            decoyHint.Foreground = palette.TextMuted;
            decoyHint.Text = T("点击上述选项组或单选框时，探针判定 Paired=None，原生紧凑浮窗保持隐藏。",
                               "Clicking this group or radio buttons evaluates to Paired=None and keeps the picker hidden.");

            UpdateMatchBadge();
            UpdateObserverLabel(lastObservedField, latestPairedAssessment);
        }

        private void StyleSmallButton(Button btn, string text)
        {
            btn.Content = text;
            btn.Background = palette.ButtonBg;
            btn.BorderBrush = palette.ButtonBorder;
            btn.Foreground = palette.ButtonFg;
        }

        private void StartObserverThread()
        {
            observerThread = new Thread(ObserverLoop) {
                IsBackground = true,
                Name = "KagiMio.QQDemoObserver"
            };
            observerThread.SetApartmentState(ApartmentState.MTA);
            observerThread.Start();
        }

        private AppAdapterRule BuildLocalDemoRule(DemoMode currentMode)
        {
            return new AppAdapterRule {
                Product = Product.QQ,
                VerifiedVersion = AppAdapterRule.QQRule.VerifiedVersion,
                RuleVersion = AppAdapterRule.QQRule.RuleVersion + "-local-demo",
                RequireExactVersion = true,
                AllowAutoFillOnlyWithHardProof = true,
                AllowReparentedNativeEditProof = true,
                WriteCapabilityVerified = (currentMode == DemoMode.L2Autofill)
            };
        }

        private void ObserverLoop()
        {
            while (!closing) {
                try {
                    ObserveOnce();
                } catch (Exception) {
                    // Keep observer resilient without leaking details.
                }
                if (stopEvent.Wait(140)) break;
            }
        }

        private void ObserveOnce()
        {
            if (closing || rootHwnd == IntPtr.Zero || rootThread == 0 || !selfIdentity.Live) return;

            IntPtr fg = GetForegroundWindow();
            IntPtr localEdit = editHwnd;
            bool isOurForeground = (fg != IntPtr.Zero) && (fg == rootHwnd || (localEdit != IntPtr.Zero && fg == localEdit));
            if (!isOurForeground) {
                PublishObservation(null, null, new AnchorRect(), false);
                return;
            }

            // Determine active handle for local QQ-isomorphic observation:
            // when the reparented Win32 Edit(ES_PASSWORD) holds focus, pass it as active (just like QQ 9.9.37).
            IntPtr activeHwnd = fg;
            var gui = new GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (GetGUIThreadInfo(rootThread, ref gui) && localEdit != IntPtr.Zero && gui.Focus == localEdit) {
                activeHwnd = localEdit;
            }

            // Channel A: Real ProbeReader.ReadNativeTopology against our own PID & rootHwnd
            IntPtr nativeFocusHwnd;
            AnchorRect nativeAnchor;
            NativeTopologyEvidence native = ProbeReader.ReadNativeTopology(
                selfIdentity, rootHwnd, activeHwnd, rootThread, null, out nativeFocusHwnd, out nativeAnchor);

            // Channel B: Real ProbeReader.ReadDeepUia against our own rootHwnd
            CaretAndMsaaEvidence caretMsaa;
            AnchorRect uiaAnchor;
            DeepUiaEvidence deep = ProbeReader.ReadDeepUia(
                selfIdentity, new[] { selfIdentity }, rootHwnd, activeHwnd, null, out caretMsaa, out uiaAnchor);

            // Channel C: Real ProbeReader.ReadMsaa against our own handles
            ProbeReader.ReadMsaa(rootHwnd, activeHwnd, nativeFocusHwnd, caretMsaa);

            // Post-read foreground stability check (strictly local window)
            IntPtr fgAfter = GetForegroundWindow();
            bool stillForeground = (fgAfter == rootHwnd || (localEdit != IntPtr.Zero && fgAfter == localEdit));
            if (!stillForeground) {
                PublishObservation(null, null, new AnchorRect(), false);
                return;
            }

            bool isSingleEdit = deep != null && deep.Evaluated && deep.FocusedCount == 1 &&
                !deep.HasFocusConflict && deep.FocusedRole == NodeRole.Edit &&
                deep.FocusedVisible && deep.FocusedEnabled && deep.FocusedFocusable;
            bool isSingleGroup = deep != null && deep.Evaluated && deep.FocusedCount == 1 &&
                !deep.HasFocusConflict && deep.FocusedRole == NodeRole.Group && deep.FocusedVisible;

            var input = new ProbeAssessmentInput {
                Product = Product.QQ,
                AppVerified = true,
                ForegroundTarget = true,
                ObservedVersion = AppAdapterRule.QQRule.VerifiedVersion,
                SameWindowAndStable = true,
                HasFocusConflict = deep != null && deep.HasFocusConflict,
                FocusedIsSingleVisibleEdit = isSingleEdit,
                FocusedUiaIsPassword = deep != null ? deep.FocusedUiaIsPassword : null,
                FocusedIsSingleVisibleGroup = isSingleGroup,
                Native = native,
                Deep = deep,
                CaretMsaa = caretMsaa
            };

            DemoMode currentMode = mode;
            AppAdapterRule demoRule = BuildLocalDemoRule(currentMode);
            FourLayerAssessment baseEval = ProbePolicy.Evaluate(input, demoRule);
            AnchorRect anchor = (baseEval.Layer3 == Layer3PasswordProof.ConfirmedReparentedNativePasswordEdit)
                ? nativeAnchor
                : uiaAnchor;
            PairedFormAssessment paired = ProbePolicy.EvaluatePairedQQ(input, anchor.IsValid, demoRule);

            PublishObservation(baseEval, paired, anchor, true);
        }

        private void PublishObservation(FourLayerAssessment baseEval, PairedFormAssessment paired,
                                        AnchorRect anchor, bool inForeground)
        {
            if (closing) return;
            lock (stateLock) {
                latestBaseAssessment = baseEval;
                latestPairedAssessment = paired;
                latestAnchor = anchor;
            }

            Dispatcher.BeginInvoke(new Action(delegate {
                if (closing || !IsVisible) return;
                PairedFieldKind kind = paired != null ? paired.Field : PairedFieldKind.None;
                if (kind != lastObservedField) {
                    if (kind == PairedFieldKind.None || kind == PairedFieldKind.NotLoginForm) {
                        dismissedField = PairedFieldKind.None;
                    } else if (dismissedField != kind) {
                        dismissedField = PairedFieldKind.None;
                    }
                    lastObservedField = kind;
                }

                UpdateObserverLabel(kind, paired);

                if (!inForeground || paired == null || !paired.CanShowPreviewPopup ||
                    !anchor.IsValid || dismissedField == kind) {
                    if (picker != null && picker.IsVisible) picker.Hide();
                    return;
                }

                ShowCompactPicker(kind, anchor);
            }), DispatcherPriority.Background);
        }

        private void UpdateObserverLabel(PairedFieldKind kind, PairedFormAssessment paired)
        {
            if (observerLine == null) return;
            if (paired == null) {
                observerLine.Text = T("探针观察：等待焦点进入本地演示输入框",
                                      "Observer: waiting for focus in local demo fields");
                return;
            }
            string detail;
            switch (kind) {
                case PairedFieldKind.PairedReparentedPasswordEdit:
                    detail = T("PairedReparentedPasswordEdit · 5项硬证据通过",
                               "PairedReparentedPasswordEdit · 5-way hard proof verified");
                    break;
                case PairedFieldKind.PairedAccountEdit:
                    detail = T("PairedAccountEdit · 已配对本地密码框",
                               "PairedAccountEdit · paired with visible password Edit");
                    break;
                case PairedFieldKind.NotLoginForm:
                    detail = T("NotLoginForm · 无可见密码框，已拦截浮窗",
                               "NotLoginForm · no visible password Edit, popup blocked");
                    break;
                case PairedFieldKind.Ambiguous:
                    detail = T("Ambiguous · 多输入框冲突，已拦截",
                               "Ambiguous · multiple fields, blocked");
                    break;
                default:
                    detail = T("None · 非目标输入框（浮窗隐藏）",
                               "None · non-target control (picker hidden)");
                    break;
            }
            string action = (mode == DemoMode.L4ProtectedAssist)
                ? T("L4 受保护降级", "L4 Protected Assist")
                : (paired.CanAllowAutofill ? T("L2 允许填充", "L2 Autofill Ready") : T("仅预览", "Preview Only"));
            observerLine.Text = T("探针状态：", "Probe: ") + detail + " · " + action;
        }

        private void ShowCompactPicker(PairedFieldKind kind, AnchorRect anchor)
        {
            if (picker == null || closing) return;
            bool l4Mode = (mode == DemoMode.L4ProtectedAssist);
            string tag;
            if (l4Mode) {
                tag = T("L4 受保护复制模式", "L4 Protected Copy Mode");
            } else if (kind == PairedFieldKind.PairedReparentedPasswordEdit) {
                tag = T("QQ 同构密码框 · L2 演示", "QQ Password Box · L2 Demo");
            } else {
                tag = T("QQ 同构账号框 · L2 演示", "QQ Account Box · L2 Demo");
            }

            string[] names = new string[Accounts.Length];
            string[] logins = new string[Accounts.Length];
            for (int i = 0; i < Accounts.Length; i++) {
                names[i] = english ? Accounts[i].NameEn : Accounts[i].NameZh;
                logins[i] = Accounts[i].Login;
            }

            picker.Present(
                anchor,
                tag,
                T("收起", "Dismiss"),
                names,
                logins,
                l4Mode,
                delegate(int index) { OnCandidateChosen(index); },
                delegate {
                    dismissedField = kind;
                    if (picker != null) picker.Hide();
                });
        }

        private void OnCandidateChosen(int index)
        {
            if (index < 0 || index >= Accounts.Length || closing) return;
            FictionalAccount account = Accounts[index];

            if (mode == DemoMode.L4ProtectedAssist) {
                RunL4ProtectedCopy(account);
                return;
            }

            // L2 Autofill mode: strict pre-write re-verification on foreground, PID, HWND, class, ES_PASSWORD, visibility, non-readonly.
            if (!VerifyLocalTargetsBeforeL2Write()) {
                if (picker != null && picker.IsVisible) picker.Hide();
                return;
            }

            accountBox.Text = account.Login;
            IntPtr res;
            IntPtr sent = SendMessageTimeoutW(
                editHwnd, WmSetText, IntPtr.Zero, account.Secret,
                SmtoAbortIfHung, 500u, out res);

            dismissedField = lastObservedField;
            if (picker != null && picker.IsVisible) picker.Hide();
            if (sent != IntPtr.Zero) {
                UpdateMatchBadge();
            }
        }

        private bool VerifyLocalTargetsBeforeL2Write()
        {
            if (mainWindowDecoy || rootHwnd == IntPtr.Zero || editHwnd == IntPtr.Zero) return false;
            if (!IsWindow(rootHwnd) || !IsWindow(editHwnd)) return false;

            // 1) Foreground & process isolation check (must be our own demo window)
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            int fgPid;
            if (GetWindowThreadProcessId(fg, out fgPid) == 0 || fgPid != selfPid) return false;
            if (fg != rootHwnd && fg != editHwnd && GetAncestor(fg, GaRoot) != rootHwnd) return false;

            // 2) Reparented Edit HWND ownership, parent, class, style, visibility, enabled, non-readonly check
            int editPid;
            uint editThread = GetWindowThreadProcessId(editHwnd, out editPid);
            if (editThread == 0 || editPid != selfPid || editThread != rootThread) return false;
            if (GetAncestor(editHwnd, GaParent) != rootHwnd || GetAncestor(editHwnd, GaRoot) != rootHwnd) return false;
            if (!IsWindowVisible(editHwnd) || !IsWindowEnabled(editHwnd) || !IsWindowEnabled(rootHwnd)) return false;

            var cls = new StringBuilder(16);
            int clsLen = GetClassNameW(editHwnd, cls, cls.Capacity);
            if (clsLen != 4 || !String.Equals(cls.ToString(), "Edit", StringComparison.OrdinalIgnoreCase)) return false;

            uint style = GetWindowLongW(editHwnd, GwlStyle);
            if ((style & WsChild) != 0 || (style & WsPopup) != 0) return false;
            if ((style & EsPassword) == 0 || (style & EsMultiline) != 0 || (style & EsReadOnly) != 0) return false;

            // 3) Policy assessment must currently authorize autofill
            PairedFormAssessment currentPaired;
            lock (stateLock) { currentPaired = latestPairedAssessment; }
            if (currentPaired == null || !currentPaired.CanAllowAutofill) return false;

            return true;
        }

        private void RunL4ProtectedCopy(FictionalAccount account)
        {
            // Clear any previous unchanged protected copy first.
            if (activeL4Session != null && activeL4Session.HasActiveCopy) {
                activeL4Session.ClearIfUnchanged();
            }

            // Build L4 degraded assessment (WriteCapabilityVerified == false -> Layer4 = DegradeToL4ProtectedAssist).
            FourLayerAssessment l4Assessment;
            lock (stateLock) { l4Assessment = latestBaseAssessment; }
            if (l4Assessment == null || l4Assessment.Layer4 != Layer4Action.DegradeToL4ProtectedAssist) {
                l4Assessment = ProbePolicy.Evaluate(new ProbeAssessmentInput {
                    Product = Product.QQ,
                    AppVerified = true,
                    ForegroundTarget = true,
                    ObservedVersion = AppAdapterRule.QQRule.VerifiedVersion,
                    SameWindowAndStable = true,
                    FocusedIsSingleVisibleGroup = true
                }, BuildLocalDemoRule(DemoMode.L4ProtectedAssist));
            }

            var vault = new MockVaultEntry[Accounts.Length];
            for (int i = 0; i < Accounts.Length; i++) {
                vault[i] = new MockVaultEntry {
                    Id = Accounts[i].Id,
                    Alias = english ? Accounts[i].NameEn : Accounts[i].NameZh,
                    MaskedAccount = Accounts[i].Masked,
                    AppProduct = Product.QQ,
                    FictionalSecret = Accounts[i].Secret
                };
            }

            var session = new L4AssistSession(l4Assessment, Product.QQ, vault, clipboardSink);
            bool copied = session.RequestProtectedCopy(account.Id);
            dismissedField = lastObservedField;
            if (picker != null && picker.IsVisible) picker.Hide();

            if (!copied) {
                l4Banner.Visibility = Visibility.Visible;
                l4BannerText.Text = T("L4 受保护复制失败（剪贴板被占用）。未写入密码框。",
                                      "L4 protected copy failed (clipboard busy). Password box untouched.");
                return;
            }

            activeL4Session = session;
            l4SecondsLeft = 15;
            l4Banner.Visibility = Visibility.Visible;
            UpdateL4BannerText(account);
            l4Timer.Stop();
            l4Timer.Start();
        }

        private void UpdateL4BannerText(FictionalAccount account)
        {
            string alias = account != null ? (english ? account.NameEn : account.NameZh) : "";
            l4BannerText.Text = String.Format(
                T("L4 已受保护复制「{0}」密码（排除历史/监控），未自动填表。请手动按 Ctrl+V 粘贴（{1}s 后如未变更自动清空）。",
                  "L4 protected copy ready for {0} (history/monitor excluded; no autofill). Press Ctrl+V manually ({1}s auto-clear)."),
                alias, l4SecondsLeft);
        }

        private void OnL4TimerTick(object sender, EventArgs e)
        {
            if (activeL4Session == null || !activeL4Session.HasActiveCopy) {
                l4Timer.Stop();
                return;
            }
            l4SecondsLeft--;
            if (l4SecondsLeft <= 0) {
                ClearL4ClipboardNow(false);
            } else {
                l4BannerText.Text = String.Format(
                    T("L4 受保护剪贴板生效中（排除历史/监控）· 请手动按 Ctrl+V 粘贴 · {0}s 后如未变更自动清空",
                      "L4 protected clipboard active (history/monitor excluded) · Press Ctrl+V · auto-clear in {0}s"),
                    l4SecondsLeft);
            }
        }

        private void ClearL4ClipboardNow(bool manual)
        {
            l4Timer.Stop();
            if (activeL4Session == null) {
                l4Banner.Visibility = Visibility.Collapsed;
                return;
            }
            bool cleared = activeL4Session.ClearIfUnchanged();
            if (cleared) {
                l4BannerText.Text = manual
                    ? T("已立即清空受保护剪贴板。", "Protected clipboard cleared immediately.")
                    : T("15 秒已到，受保护剪贴板已自动清空。", "15s elapsed; protected clipboard auto-cleared.");
            } else {
                l4BannerText.Text = T("检测到剪贴板已变更，已跳过清理以保护你的新复制内容。",
                                      "Clipboard changed externally; skipped clear to preserve your copy.");
            }
            activeL4Session = null;
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            closing = true;
            stopEvent.Set();
            if (l4Timer != null) l4Timer.Stop();
            if (activeL4Session != null && activeL4Session.HasActiveCopy) {
                try { activeL4Session.ClearIfUnchanged(); } catch (Exception) { }
            }
            if (observerThread != null && observerThread.IsAlive) {
                observerThread.Join(1200);
            }
            if (picker != null) {
                try { picker.Close(); } catch (Exception) { }
                picker = null;
            }
            if (editHwnd != IntPtr.Zero) {
                DestroyWindow(editHwnd);
                editHwnd = IntPtr.Zero;
            }
            if (editFont != IntPtr.Zero) {
                DeleteObject(editFont);
                editFont = IntPtr.Zero;
            }
            if (editBrush != IntPtr.Zero) {
                DeleteObject(editBrush);
                editBrush = IntPtr.Zero;
            }
            stopEvent.Dispose();
            selfIdentity.Dispose();
        }
    }
}
