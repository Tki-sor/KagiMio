using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace KagiMio
{
    // Display data only. A selection is an index in this presentation, never a credential.
    internal sealed class PickerWindow : Window
    {
        private const int ExStyle = -20, NoActivate = 0x08000000, ToolWindow = 0x80;
        private const int MouseActivate = 0x21, DoNotActivate = 3;
        private const uint KeepSize = 1, KeepZ = 4, KeepFocus = 16;
        private const int HeaderHeight = 36, RowHeight = 44, Shadow = 10;
        private readonly string heading, closeLabel;
        private readonly ControlTemplate buttonTemplate;
        private int presentation;

        public PickerWindow(bool english)
        {
            heading = english ? "Fill with a demo account" : "选择模拟账号填充";
            closeLabel = english ? "Dismiss" : "收起";
            Title = "KagiMio · " + heading;
            AutomationProperties.SetAutomationId(this, "MioPicker");
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = ShowActivated = Focusable = false;
            Topmost = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            buttonTemplate = CreateButtonTemplate();
            SourceInitialized += delegate
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(hwnd).AddHook(DoNotStealFocus);
                SetWindowLong(hwnd, ExStyle, GetWindowLong(hwnd, ExStyle) | NoActivate | ToolWindow);
            };
            IsVisibleChanged += delegate { if (!IsVisible) presentation++; };
        }

        private static IntPtr DoNotStealFocus(IntPtr hwnd, int msg, IntPtr wParam,
                                              IntPtr lParam, ref bool handled)
        {
            if (msg != MouseActivate) return IntPtr.Zero;
            handled = true;
            return new IntPtr(DoNotActivate); // Keep the click, leave keyboard focus on the field.
        }

        public void Present(Rect anchorPixels, string[] names, string[] logins,
                            Action<int> choose, Action dismiss)
        {
            int token = ++presentation;
            if (names == null || logins == null || names.Length == 0 || names.Length != logins.Length ||
                choose == null || dismiss == null || anchorPixels.IsEmpty || anchorPixels.Width <= 0 ||
                anchorPixels.Height <= 0 || !WithinDesktopRange(anchorPixels))
            {
                Hide();
                return;
            }

            var anchor = new NativeRect {
                Left = (int)Math.Floor(anchorPixels.Left), Top = (int)Math.Floor(anchorPixels.Top),
                Right = (int)Math.Ceiling(anchorPixels.Right), Bottom = (int)Math.Ceiling(anchorPixels.Bottom)
            };
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr monitor = MonitorFromRect(ref anchor, 0);
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            {
                Hide();
                return;
            }

            Content = BuildCard(names, logins, choose, dismiss, token);
            IntPtr hwnd = new WindowInteropHelper(this).EnsureHandle();
            // Place before showing. On a monitor change WPF may update its device scale during the move.
            if (!Place(hwnd, anchor, info.Work, names.Length)) { Hide(); return; }
            if (!IsVisible) Show();
            if (!Place(hwnd, anchor, info.Work, names.Length)) Hide();
        }

        private static bool WithinDesktopRange(Rect r)
        {
            return r.Left > int.MinValue && r.Top > int.MinValue &&
                   r.Right < int.MaxValue && r.Bottom < int.MaxValue;
        }

        private bool Place(IntPtr hwnd, NativeRect field, NativeRect work, int count)
        {
            double scale = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
            int gap = (int)Math.Ceiling(5 * scale);
            int below = work.Bottom - field.Bottom - gap, above = field.Top - work.Top - gap;
            double cardWidth = Math.Min((work.Right - work.Left) / scale - 2 * Shadow,
                                       Math.Max(292, Math.Min(400, (field.Right - field.Left) / scale)));
            double desired = HeaderHeight + 8 + RowHeight * Math.Min(count, 6);
            bool flip = below < (desired + Shadow) * scale && above > below;
            double cardHeight = Math.Min(desired, Math.Floor((flip ? above : below) / scale) - Shadow);
            if (cardWidth < 220 || cardHeight < HeaderHeight + RowHeight + 8) return false;

            Width = cardWidth + 2 * Shadow;
            Height = cardHeight + 2 * Shadow;
            int inset = (int)Math.Round(Shadow * scale);
            int x = Math.Max(work.Left, Math.Min(field.Left - inset, work.Right - (int)Math.Ceiling(Width * scale)));
            int y = flip ? field.Top - gap - (int)Math.Ceiling(Height * scale) + inset
                         : field.Bottom + gap - inset;
            return SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, KeepSize | KeepZ | KeepFocus);
        }

        private Border BuildCard(string[] names, string[] logins, Action<int> choose, Action dismiss, int token)
        {
            var content = new DockPanel { Margin = new Thickness(6, 0, 6, 6) };
            var header = new DockPanel { Height = HeaderHeight, Margin = new Thickness(10, 0, 1, 0) };
            DockPanel.SetDock(header, Dock.Top);
            content.Children.Add(header);
            var close = MakeButton("MioDismiss", closeLabel, token, dismiss);
            close.Width = close.Height = 28;
            close.Content = DrawIcon("M1,1 L11,11 M11,1 L1,11", "#5E718D", 1.6);
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            var key = DrawIcon("M7,8 A4,4 0 1 1 8.5,6.5 L15,13 L13,15 L11,13 L10,14 L9,13 L10,12 Z M4,4 L4.4,4.4",
                               "#54677F", 1.35);
            key.Margin = new Thickness(0, 0, 9, 0);
            header.Children.Add(key);
            header.Children.Add(Label(heading, 12, "#54677F", FontWeights.SemiBold));

            var items = new StackPanel();
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                var item = MakeButton("MioPick" + i, names[i] + "  " + logins[i], token,
                                      delegate { choose(index); });
                item.Height = RowHeight;
                item.Content = AccountRow(names[i], logins[i]);
                items.Children.Add(item);
            }
            content.Children.Add(new ScrollViewer {
                Content = items, Focusable = false, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            });
            return new Border {
                Margin = new Thickness(Shadow), CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1), BorderBrush = Paint("#D6DFEC"),
                Background = Paint("#FBFDFF"),
                Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270,
                                                Color = Color.FromRgb(41, 64, 116), Opacity = .19 },
                Child = content
            };
        }

        private static DockPanel AccountRow(string name, string login)
        {
            var row = new DockPanel { Margin = new Thickness(11, 0, 14, 0) };
            var arrow = DrawIcon("M1,1 L5,5 L1,9", "#54677F", 1.3);
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var person = DrawIcon("M4,4 A3,3 0 1 1 10,4 A3,3 0 1 1 4,4 Z M1,15 V14 A6,5 0 0 1 13,14 V15 Z",
                                  "#263D58", 1.35);
            person.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(person);
            var alias = Label(name, 14, "#1A2C45", FontWeights.SemiBold);
            alias.Width = 38;
            alias.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(alias);
            var username = Label(login, 13, "#54677F", FontWeights.Normal);
            username.Margin = new Thickness(0, 0, 9, 0);
            row.Children.Add(username);
            return row;
        }

        private Button MakeButton(string id, string label, int token, Action action)
        {
            var button = new Button { Focusable = false, IsTabStop = false, Cursor = Cursors.Hand,
                                      Template = buttonTemplate };
            AutomationProperties.SetAutomationId(button, id);
            AutomationProperties.SetName(button, label);
            button.Click += delegate
            {
                if (!IsVisible || token != presentation) return;
                presentation++; // Ignore double clicks or an Invoke queued against an old target.
                action();
            };
            return button;
        }

        private static ControlTemplate CreateButtonTemplate()
        {
            var frame = new FrameworkElementFactory(typeof(Border), "Frame");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Paint("#E6F0FF"), "Frame"));
            template.Triggers.Add(hover);
            var down = new Trigger { Property = Button.IsPressedProperty, Value = true };
            down.Setters.Add(new Setter(Border.BackgroundProperty, Paint("#D8E7FF"), "Frame"));
            template.Triggers.Add(down);
            return template;
        }

        private static Path DrawIcon(string path, string color, double stroke)
        {
            return new Path { Data = Geometry.Parse(path), Stroke = Paint(color), StrokeThickness = stroke,
                              StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                              StrokeEndLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center,
                              HorizontalAlignment = HorizontalAlignment.Center };
        }

        private static TextBlock Label(string text, double size, string color, FontWeight weight)
        {
            return new TextBlock { Text = text, FontSize = size, FontWeight = weight, Foreground = Paint(color),
                                   TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }

        private static Brush Paint(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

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
    }
}
