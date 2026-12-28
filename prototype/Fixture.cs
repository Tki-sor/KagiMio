using System;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace KagiMio
{
    // Standalone local target. It has no reference to the filler's state or vault.
    internal sealed class Fixture : Window
    {
        private sealed class Copy
        {
            public string Title, Badge, Heading, Note, User, Password, Other, Hint;
            public string Clear, Waiting, Partial, Mismatch, Success;
            public string[] Names;

            public static Copy Load(bool english)
            {
                if (english) return new Copy {
                    Title = "KagiMio · Autofill test", Badge = "Offline demo",
                    Heading = "Click a field and pick an account",
                    Note = "Use only the demo accounts. Nothing is saved or sent.",
                    User = "Username", Password = "Password", Clear = "Reset",
                    Other = "Regular text field", Hint = "No suggestions should appear here.",
                    Waiting = "Waiting for a selection", Partial = "One field filled",
                    Mismatch = "Demo values do not match", Success = "✓  {0} · Both fields match",
                    Names = new[] { "Mio", "Sora", "Rin" }
                };
                return new Copy {
                    Title = "KagiMio · 自动填充测试", Badge = "离线演示",
                    Heading = "点击输入框，选择账号",
                    Note = "仅使用虚构账号。此窗口不会登录、保存或发送数据。",
                    User = "用户名", Password = "密码", Clear = "清空",
                    Other = "普通文本框", Hint = "点击这里时，不应出现账号候选窗。",
                    Waiting = "等待选择账号", Partial = "已填入一项",
                    Mismatch = "与演示账号不匹配", Success = "✓  {0} · 用户名和密码均匹配",
                    Names = new[] { "澪", "空", "凛" }
                };
            }
        }

        // The click counter contains no field data. A new event invalidates stale selections.
        private const string Stamp = "KagiMio.Click";
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetPropW(IntPtr hwnd, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr RemovePropW(IntPtr hwnd, string name);
        private int serial;
        private IntPtr handle;

        private readonly Copy copy;
        private readonly TextBox user, other;
        private readonly PasswordBox password;
        private readonly TextBlock result;

        [STAThread]
        public static void Main(string[] args)
        {
            var app = new Application();
            app.Run(new Fixture(Copy.Load(Array.IndexOf(args, "--en") >= 0)));
        }

        private Fixture(Copy labels)
        {
            copy = labels;
            Title = labels.Title;
            AutomationProperties.SetAutomationId(this, "MioTestWindow");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanMinimize;
            Width = Math.Min(486, SystemParameters.WorkArea.Width);
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            var view = (FrameworkElement)XamlReader.Parse(Layout);
            Content = view;
            var surface = (FrameworkElement)view.FindName("Surface");
            user = (TextBox)view.FindName("MioUser");
            password = (PasswordBox)view.FindName("MioPass");
            other = (TextBox)view.FindName("MioOther");
            result = (TextBlock)view.FindName("MioResult");
            var clear = (Button)view.FindName("Reset");
            clear.Content = copy.Clear;
            ((TextBlock)view.FindName("Badge")).Text = copy.Badge;
            ((TextBlock)view.FindName("Heading")).Text = copy.Heading;
            ((TextBlock)view.FindName("Note")).Text = copy.Note;
            ((TextBlock)view.FindName("Hint")).Text = copy.Hint;
            NameField(view, user, copy.User);
            NameField(view, password, copy.Password);
            NameField(view, other, copy.Other);
            user.TextChanged += delegate { UpdateResult(); };
            password.PasswordChanged += delegate { UpdateResult(); };
            clear.Click += delegate {
                surface.Focus();
                password.Clear();
                user.Clear();
                other.Clear();
            };
            UpdateResult();

            SourceInitialized += delegate { handle = new WindowInteropHelper(this).Handle; };
            Loaded += delegate { surface.Focus(); };
            PreviewMouseDown += delegate {
                Advance();
                if (!user.IsMouseOver && !password.IsMouseOver && !other.IsMouseOver)
                    surface.Focus();
            };
            AddHandler(Keyboard.GotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(delegate { Advance(); }), true);
            Deactivated += delegate { Advance(); };
            Closing += delegate {
                RemovePropW(handle, Stamp);
                handle = IntPtr.Zero;
            };
        }

        private static void NameField(FrameworkElement view, Control field, string title)
        {
            ((TextBlock)view.FindName(field.Name + "Label")).Text = title;
            AutomationProperties.SetName(field, title);
        }

        private void Advance()
        {
            if (handle != IntPtr.Zero && !SetPropW(handle, Stamp, new IntPtr(++serial)))
                Close();
        }

        // Match local dummy data only. Avoid making a managed string from user input.
        private static bool Matches(SecureString input, string expected)
        {
            if (input.Length != expected.Length) return false;
            IntPtr buffer = Marshal.SecureStringToBSTR(input);
            try {
                for (int i = 0; i < expected.Length; i++)
                    if (Marshal.ReadInt16(buffer, i * 2) != expected[i]) return false;
                return true;
            }
            finally { Marshal.ZeroFreeBSTR(buffer); }
        }

        private void UpdateResult()
        {
            using (SecureString value = password.SecurePassword)
            {
                bool hasUser = user.Text.Length > 0, hasPass = value.Length > 0;
                result.Foreground = (Brush)FindInView("Muted");
                if (!hasUser || !hasPass) {
                    result.Text = hasUser || hasPass ? copy.Partial : copy.Waiting;
                    return;
                }
                int match = -1;
                switch (user.Text) {
                    case "mio@example.test":  if (Matches(value, "Mio!Demo-01")) match = 0; break;
                    case "sora@example.test": if (Matches(value, "Sora!Demo-02")) match = 1; break;
                    case "rin@example.test":  if (Matches(value, "Rin!Demo-03")) match = 2; break;
                }
                result.Foreground = (Brush)FindInView(match >= 0 ? "Success" : "Error");
                result.Text = match >= 0 ? String.Format(copy.Success, copy.Names[match]) : copy.Mismatch;
            }
        }

        private object FindInView(string key) { return ((FrameworkElement)Content).FindResource(key); }

        // Static embedded XAML only, with no interpolation of input or external resources.
        private const string Layout = @"
<ScrollViewer xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
              xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
              VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
  <ScrollViewer.Background>
    <LinearGradientBrush StartPoint='0,0' EndPoint='0.94,1'>
      <GradientStop Offset='0' Color='#E7F6FF'/>
      <GradientStop Offset='0.55' Color='#F5F8FE'/>
      <GradientStop Offset='1' Color='#F0EDFF'/>
    </LinearGradientBrush>
  </ScrollViewer.Background>
  <ScrollViewer.Resources>
    <SolidColorBrush x:Key='Muted' Color='#52657D'/>
    <SolidColorBrush x:Key='Success' Color='#087267'/>
    <SolidColorBrush x:Key='Error' Color='#A54457'/>
    <Style TargetType='TextBlock'>
      <Setter Property='FontSize' Value='13'/>
      <Setter Property='Foreground' Value='#243754'/>
      <Setter Property='TextWrapping' Value='Wrap'/>
    </Style>
    <Style TargetType='Control' x:Key='Field'>
      <Setter Property='FontSize' Value='15'/>
      <Setter Property='Foreground' Value='#1F3454'/>
      <Setter Property='Height' Value='44'/>
      <Setter Property='Margin' Value='0,7,0,0'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
      <Setter Property='Padding' Value='11,0'/>
      <Setter Property='Background' Value='#F9FBFF'/>
      <Setter Property='BorderBrush' Value='#C5D4E8'/>
      <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Control'>
            <Border x:Name='Box' Background='{TemplateBinding Background}'
                    BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='9'>
              <ScrollViewer x:Name='PART_ContentHost' Focusable='False'
                            HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'>
                <Setter TargetName='Box' Property='BorderBrush' Value='#809AD4'/>
              </Trigger>
              <Trigger Property='IsKeyboardFocusWithin' Value='True'>
                <Setter TargetName='Box' Property='BorderBrush' Value='#516ED2'/>
                <Setter TargetName='Box' Property='BorderThickness' Value='2'/>
                <Setter TargetName='Box' Property='Background' Value='White'/>
              </Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </ScrollViewer.Resources>
  <StackPanel x:Name='Surface' Focusable='True' KeyboardNavigation.IsTabStop='False'
              Background='Transparent' FocusVisualStyle='{x:Null}'>
    <Grid Margin='29,24,29,0'>
      <StackPanel Orientation='Horizontal'>
        <Border CornerRadius='12' Width='38' Height='38'>
          <Border.Background>
            <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
              <GradientStop Offset='0' Color='#359DC8'/>
              <GradientStop Offset='1' Color='#8066D8'/>
            </LinearGradientBrush>
          </Border.Background>
          <Canvas Width='28' Height='28'>
            <Path Stroke='White' StrokeThickness='2' StrokeLineJoin='Round' StrokeStartLineCap='Round'
                  StrokeEndLineCap='Round'
                  Data='M12,16 C9,12 11,6 16,6 L18,3 L21,6 L25,5 L24,10 C27,16 19,21 14,18 L8,24 L4,24 L4,20 L12,12'/>
            <Ellipse Width='4' Height='4' Fill='#FFDE8C' Canvas.Left='16' Canvas.Top='10'/>
          </Canvas>
        </Border>
        <TextBlock Text='KagiMio' FontFamily='Segoe UI' FontSize='20' FontWeight='SemiBold'
                   VerticalAlignment='Center' Margin='10,0,0,0'/>
      </StackPanel>
      <Border HorizontalAlignment='Right' VerticalAlignment='Center' Background='#C9FFFFFF'
              Padding='11,5' CornerRadius='14'>
        <StackPanel Orientation='Horizontal'>
          <Ellipse Fill='#288A87' Width='7' Height='7' Margin='0,0,7,0'/>
          <TextBlock x:Name='Badge' FontSize='12' Foreground='#336274'/>
        </StackPanel>
      </Border>
    </Grid>
    <TextBlock x:Name='Heading' FontSize='23' FontWeight='SemiBold' Margin='29,23,22,0'/>
    <TextBlock x:Name='Note' Foreground='{StaticResource Muted}' Margin='30,7,24,0'/>
    <Border Background='#F9FFFFFF' CornerRadius='17' Margin='23,20,23,0' Padding='21,18,21,14'
            BorderBrush='#DAE4F1' BorderThickness='1'>
      <StackPanel>
        <TextBlock x:Name='MioUserLabel' FontWeight='SemiBold'/>
        <TextBox x:Name='MioUser' AutomationProperties.AutomationId='MioUser'
                 Style='{StaticResource Field}' IsUndoEnabled='False' MaxLength='128'/>
        <TextBlock x:Name='MioPassLabel' FontWeight='SemiBold' Margin='0,16,0,0'/>
        <PasswordBox x:Name='MioPass' AutomationProperties.AutomationId='MioPass'
                     Style='{StaticResource Field}' MaxLength='128'/>
        <DockPanel Margin='0,15,0,0'>
          <Button x:Name='Reset' AutomationProperties.AutomationId='MioReset' DockPanel.Dock='Right'
                  Foreground='#3857AA' Cursor='Hand' MinWidth='65' Height='32' FontSize='13'>
            <Button.Template>
              <ControlTemplate TargetType='Button'>
                <Border x:Name='ButtonSurface' Background='#EDF2FC' CornerRadius='8'>
                  <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property='IsMouseOver' Value='True'>
                    <Setter TargetName='ButtonSurface' Property='Background' Value='#DEE9FF'/>
                  </Trigger>
                  <Trigger Property='IsPressed' Value='True'>
                    <Setter TargetName='ButtonSurface' Property='Background' Value='#CFDDFB'/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Button.Template>
          </Button>
          <TextBlock x:Name='MioResult' AutomationProperties.AutomationId='MioResult'
                     VerticalAlignment='Center' Margin='0,0,8,0'/>
        </DockPanel>
      </StackPanel>
    </Border>
    <StackPanel Margin='45,20,45,25'>
      <TextBlock x:Name='MioOtherLabel' FontWeight='SemiBold'/>
      <TextBox x:Name='MioOther' AutomationProperties.AutomationId='MioOther'
               Style='{StaticResource Field}' IsUndoEnabled='False' MaxLength='128'/>
      <TextBlock x:Name='Hint' FontSize='12' Foreground='{StaticResource Muted}' Margin='0,8,0,0'/>
    </StackPanel>
  </StackPanel>
</ScrollViewer>";
    }
}
