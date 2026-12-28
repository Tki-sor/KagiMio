using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;

namespace KagiMio.Compatibility
{
    // No values are read. Standard accessibility metadata, never private IDs,
    // associates a labelled username with one visible password field.
    internal sealed class Fields
    {
        public AutomationElement User, Pass;
        public ValuePattern UserWriter, PassWriter;
        public int[] UserId, PassId, DocumentId;
        public Rect UserBox, PassBox;
        public IntPtr Foreground;
        public int Focus, Other, AccessibleFocus;
        public bool PasswordFocused;
        public Rect Anchor { get { return PasswordFocused ? PassBox : UserBox; } }

        public bool SameForm(Fields next)
        {
            return next != null && UserBox == next.UserBox && PassBox == next.PassBox &&
                (DocumentId==null ? next.DocumentId==null :
                    next.DocumentId!=null && DocumentId.SequenceEqual(next.DocumentId)) &&
                UserId.SequenceEqual(next.UserId) && PassId.SequenceEqual(next.PassId);
        }

        public bool Matches(Fields next)
        {
            return SameForm(next) && Foreground == next.Foreground && Focus == next.Focus && Other == next.Other &&
                AccessibleFocus == next.AccessibleFocus &&
                PasswordFocused == next.PasswordFocused;
        }

        public bool Transfer(Fields next, bool password)
        {
            // Providers differ in whether they raise a WinEvent for logical
            // child focus. An extra focus event or a click invalidates the move.
            return SameForm(next) && Foreground == next.Foreground && Other == next.Other && PasswordFocused != password &&
                next.PasswordFocused == password && (Focus == next.Focus || Focus + 1 == next.Focus) &&
                (AccessibleFocus == next.AccessibleFocus || AccessibleFocus + 1 == next.AccessibleFocus);
        }

        public static bool Hit(Rect bounds, Point? click)
        {
            return click.HasValue && !bounds.IsEmpty && bounds.Contains(click.Value);
        }
    }

    internal sealed class Inspector
    {
        private readonly int pid;
        public readonly Signals Events;
        public readonly bool Win32;
        public readonly bool ObserveFocus;
        private readonly bool electron;
        public Inspector(int pid, Signals events, bool win32, bool observeFocus, bool electron)
        {
            this.pid = pid; Events = events; Win32 = win32; ObserveFocus = observeFocus;
            this.electron = electron;
        }

        public static bool Label(string text, string zh, string en)
        {
            if (String.IsNullOrWhiteSpace(text)) return false;
            var name = text.Replace("&", "").Trim().TrimEnd('：', ':').Trim();
            return name == zh || String.Equals(name, en, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesLabel(string text, bool password)
        {
            return password ? Label(text, "密码", "Password") :
                Label(text, "用户名", "Username") || Label(text, "账号", "Account") || Label(text, "邮箱", "Email");
        }

        private bool HasLabel(AutomationElement edit, bool password)
        {
            string name = edit.Current.Name;
            if (!String.IsNullOrWhiteSpace(name) && !MatchesLabel(name, password)) return false;
            var label = edit.Current.LabeledBy;
            if (label != null && (label.Current.ProcessId != pid ||
                !MatchesLabel(label.Current.Name,password))) return false;
            return label != null || !String.IsNullOrWhiteSpace(name);
        }

        private static bool Valid(Rect r)
        {
            return !r.IsEmpty && r.Width > 0 && r.Height > 0 &&
                !double.IsInfinity(Math.Abs(r.X) + Math.Abs(r.Y) + r.Width + r.Height) &&
                !double.IsNaN(r.X + r.Y);
        }

        private ValuePattern Writer(AutomationElement e, bool password)
        {
            var c = e.Current;
            object raw;
            if (c.ProcessId != pid || c.ControlType != ControlType.Edit || c.IsPassword != password ||
                c.IsOffscreen || !c.IsEnabled || !c.IsKeyboardFocusable || !Valid(c.BoundingRectangle) ||
                !e.TryGetCurrentPattern(ValuePattern.Pattern, out raw)) return null;
            var pattern = raw as ValuePattern;
            return pattern == null || pattern.Current.IsReadOnly ? null : pattern;
        }

        public Fields Inspect()
        {
            try
            {
                var f = new Fields { Focus = Events.Focus, Other = Events.Other,
                    AccessibleFocus=Events.AccessibleFocus, Foreground = Events.Foreground };
                if (f.Foreground == IntPtr.Zero || (electron && !Events.BrowserRoot)) return null;
                var root = AutomationElement.FromHandle(Events.Window);
                if (root.Current.ProcessId != pid || root.Current.NativeWindowHandle != Events.Window.ToInt32())
                    return null;
                if (electron)
                {
                    root=ElectronWindow.Document(root,pid);
                    if (root==null || !Events.InFront) return null;
                    f.DocumentId=root.GetRuntimeId();
                    if (f.DocumentId==null || f.DocumentId.Length==0) return null;
                }
                var edits = root.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
                if (edits.Count==0)
                {
                    // Chromium may expose its accessibility tree lazily. A normal
                    // UIA document query is sufficient on some versions.
                    foreach (AutomationElement node in root.FindAll(TreeScope.Descendants,
                        System.Windows.Automation.Condition.TrueCondition))
                    {
                        if (node.Current.ControlType == ControlType.Document && node.Current.ProcessId == pid)
                            node.GetCurrentPropertyValue(AutomationElement.IsKeyboardFocusableProperty);
                    }
                    return null;
                }
                foreach (AutomationElement edit in edits)
                {
                    if (edit.Current.ProcessId != pid) return null;
                    if (edit.Current.IsPassword)
                    {
                        if (f.Pass != null || !HasLabel(edit, true)) return null;
                        f.Pass = edit;
                    }
                    else if (HasLabel(edit, false))
                    {
                        if (f.User != null) return null;
                        f.User = edit;
                    }
                }
                if (f.User == null || f.Pass == null) return null;
                f.PasswordFocused = f.Pass.Current.HasKeyboardFocus;
                if (f.User.Current.HasKeyboardFocus == f.PasswordFocused) return null;
                f.UserWriter = Writer(f.User, false);
                f.PassWriter = Writer(f.Pass, true);
                if (f.UserWriter == null || f.PassWriter == null) return null;

                f.UserBox = f.User.Current.BoundingRectangle;
                f.PassBox = f.Pass.Current.BoundingRectangle;
                if (!Valid(f.UserBox) || !Valid(f.PassBox) || f.UserBox.Bottom > f.PassBox.Top ||
                    f.UserBox.Right <= f.PassBox.Left || f.PassBox.Right <= f.UserBox.Left ||
                    f.PassBox.Top - f.UserBox.Bottom > 5 * Math.Max(f.UserBox.Height, f.PassBox.Height))
                    return null;
                f.UserId = f.User.GetRuntimeId();
                f.PassId = f.Pass.GetRuntimeId();
                if (f.UserId == null || f.PassId == null || f.UserId.Length==0 || f.PassId.Length==0 ||
                    f.UserId.SequenceEqual(f.PassId)) return null;
                return Current(f) ? f : null;
            }
            catch (Exception) { return null; }
        }

        public bool Current(Fields f)
        {
            return f != null && (f.PasswordFocused ? f.Pass : f.User).Current.HasKeyboardFocus &&
                (!electron || (f.DocumentId!=null && Events.BrowserRoot)) &&
                Events.Foreground == f.Foreground && Events.Focus == f.Focus && Events.Other == f.Other &&
                Events.AccessibleFocus == f.AccessibleFocus;
        }
    }
}
