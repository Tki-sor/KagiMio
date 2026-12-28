using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.XamlTypeInfo;
using Windows.Graphics;
using Windows.UI;

namespace Sample
{
    internal static class Program
    {
        [DllImport("Microsoft.WindowsAppRuntime.Bootstrap.dll", ExactSpelling = true)]
        private static extern int MddBootstrapInitialize2(uint family, IntPtr tag, ulong minimum, uint options);
        [DllImport("Microsoft.WindowsAppRuntime.Bootstrap.dll", ExactSpelling = true)]
        private static extern void MddBootstrapShutdown();

        [STAThread]
        public static int Main(string[] args)
        {
            int result = MddBootstrapInitialize2(0x00010008, IntPtr.Zero, 0, 0);
            if (result < 0) return result;
            try { return Run(Array.IndexOf(args, "--en") >= 0); }
            finally { MddBootstrapShutdown(); }
        }

        private static int Run(bool english)
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(_ =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                new LoginApp(english);
            });
            return 0;
        }
    }

    internal sealed class LoginApp : Application, IXamlMetadataProvider
    {
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
        private readonly bool english;
        private Window window;
        private readonly XamlControlsXamlMetaDataProvider provider = new XamlControlsXamlMetaDataProvider();
        public IXamlType GetXamlType(Type type) => provider.GetXamlType(type);
        public IXamlType GetXamlType(string name) => provider.GetXamlType(name);
        public XmlnsDefinition[] GetXmlnsDefinitions() => provider.GetXmlnsDefinitions();

        public LoginApp(bool english)
        {
            this.english = english;
        }

        private string Label(string zh, string en) => english ? en : zh;
        private static SolidColorBrush Ink(byte red, byte green, byte blue) =>
            new SolidColorBrush(Color.FromArgb(255, red, green, blue));

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            // Resolve WinUI resources after the application metadata provider is ready.
            Resources.MergedDictionaries.Add(new XamlControlsResources());
            window = new Window { Title = Label("登录示例 · WinUI 3", "Login sample · WinUI 3") };
            var page = new StackPanel { Margin = new Thickness(28, 22, 28, 28), Spacing = 14 };
            page.Children.Add(new TextBlock {
                Text = "WinUI 3", FontSize = 14, Foreground = Ink(65, 83, 166)
            });
            page.Children.Add(new TextBlock {
                Text = Label("本地登录表单", "Local login form"),
                FontSize = 24, Foreground = Ink(28, 47, 78)
            });
            page.Children.Add(new TextBlock {
                Text = Label("请仅使用虚构数据。此示例不会登录或保存内容。",
                             "Use fictional data only. No sign-in or storage."),
                TextWrapping = TextWrapping.Wrap, Foreground = Ink(78, 96, 125)
            });

            string searchLabel = Label("搜索", "Search");
            var search = new TextBox { Header = searchLabel, MaxLength = 128 };
            AutomationProperties.SetName(search, searchLabel);
            page.Children.Add(search);

            var form = new StackPanel { Spacing = 14 };
            string userLabel = Label("用户名", "Username");
            var user = new TextBox { Header = userLabel, MaxLength = 128 };
            AutomationProperties.SetName(user, userLabel);
            form.Children.Add(user);

            string passLabel = Label("密码", "Password");
            var password = new PasswordBox {
                Header = passLabel, PasswordRevealMode = PasswordRevealMode.Hidden, MaxLength = 128
            };
            AutomationProperties.SetName(password, passLabel);
            form.Children.Add(password);

            string prefix = Label("密码长度 ", "Password length ");
            var length = new TextBlock {
                Text = prefix + "0", FontSize = 13, Foreground = Ink(78, 96, 125)
            };
            password.PasswordChanged += (_, __) => length.Text = prefix + password.Password.Length;
            form.Children.Add(length);
            page.Children.Add(new Border {
                Child = form, Background = Ink(255, 255, 255), BorderBrush = Ink(220, 228, 244),
                BorderThickness = new Thickness(1), Padding = new Thickness(20), CornerRadius = new CornerRadius(14)
            });
            window.Content = new ScrollViewer {
                Content = page, RequestedTheme = ElementTheme.Light, Background = Ink(241, 246, 253)
            };
            double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96.0;
            window.AppWindow.Resize(new SizeInt32((int)(490 * scale), (int)(574 * scale)));
            window.Activate();
        }
    }
}
