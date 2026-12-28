using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Windows;

namespace KagiMio.Compatibility
{
    internal sealed class Request
    {
        private readonly Inspector inspector;
        private readonly Stopwatch lifetime = Stopwatch.StartNew();
        private readonly int expiry;
        private bool used;
        public Fields Last { get; private set; }
        public bool Fresh { get { return !used && InTime(); } }

        public Request(Inspector inspector, Fields origin, int expiry = 30000)
        {
            this.inspector = inspector;
            this.expiry = expiry;
            Last = origin;
        }

        private bool InTime() { return lifetime.ElapsedMilliseconds < expiry; }
        private Fields Verify()
        {
            var current = inspector.Inspect();
            return Last.Matches(current) && inspector.Current(current) && InTime() ? current : null;
        }

        // Test-only fault injection is excluded from the interactive executable.
#if VERIFY
        public Action AfterUser;
#endif

        public bool Fill(int index)
        {
            if (!Fresh || (inspector.ObserveFocus && !inspector.Events.Watching)) return false;
            used = true;
            string[] logins = DemoVault.Logins();
            if (index < 0 || index >= logins.Length) return false;
            try
            {
                var current = Verify();
                if (current == null) return Reject("original");
                if (Last.PasswordFocused && !inspector.Win32)
                {
                    current.User.SetFocus();
                    Thread.Sleep(40);
                    var moved = inspector.Inspect();
                    if (!Last.Transfer(moved, false)) return Reject("user transfer");
                    Last = moved;
                    current = Verify();
                    if (current == null) return Reject("moved");
                }
                if (inspector.Win32)
                {
                    if (!NativeEdit.Write(inspector,current,false,logins[index],InTime)) return Reject("user EDIT");
                }
                else current.UserWriter.SetValue(logins[index]);
#if VERIFY
                if (AfterUser != null) AfterUser();
#endif
                current = Verify();
                if (current == null) return Reject("before pass");
                if (inspector.Win32)
                {
                    if (!NativeEdit.Write(inspector,current,true,DemoVault.Password(index),InTime)) return Reject("password EDIT");
                }
                else current.PassWriter.SetValue(DemoVault.Password(index));
                Thread.Sleep(40);
                var result = inspector.Inspect();
                if (!Last.Matches(result) && (inspector.Win32 || !Last.Transfer(result, true)))
                    return Reject("after pass");
                Last = result;
                return true;
            }
            catch (Exception ex) { return Reject(ex.GetType().Name); }
        }

        private bool Reject(string reason)
        {
#if VERIFY
            Console.WriteLine("BLOCK {0} focusDelta={1} invalidDelta={2}",reason,inspector.Events.Focus-Last.Focus,inspector.Events.Other-Last.Other);
#endif
            return false;
        }
    }

    internal sealed class Session
    {
        private readonly PickerWindow picker;
        private readonly bool english;
        private readonly BlockingCollection<Tuple<long,int>> choices = new BlockingCollection<Tuple<long,int>>();
        private long generation;
        private Request active;
        private Fields suppressed;
#if VERIFY
        public volatile int Completed;
#endif

        public Session(PickerWindow picker, bool english)
        {
            this.picker = picker;
            this.english = english;
        }

        private void Show(Rect anchor, long id)
        {
            picker.Dispatcher.BeginInvoke(new Action(delegate {
                picker.Present(anchor, DemoVault.Names(english), DemoVault.Logins(),
                    delegate(int index) { choices.Add(Tuple.Create(id, index)); },
                    delegate { choices.Add(Tuple.Create(id, -1)); });
            }));
        }

        private void Hide()
        {
            picker.Dispatcher.BeginInvoke(new Action(picker.Hide));
            active = null;
        }

        public void Watch(Process child, Inspector inspector)
        {
            while (!child.HasExited && inspector.Events.RootAlive)
            {
                Tuple<long,int> choice;
                bool selected = choices.TryTake(out choice, 70) && choice.Item1 == generation;
                if (active != null && (!active.Fresh || selected))
                {
                    var request = active;
                    Hide();
                    if (selected && choice.Item2 >= 0)
                    {
#if VERIFY
                        if (request.Fill(choice.Item2)) Completed++;
#else
                        request.Fill(choice.Item2);
#endif
                    }
                    suppressed = request.Last;
                }

                var next = inspector.Inspect();
                if (active != null && !active.Last.Matches(next)) Hide();
                if (next == null)
                {
                    if (inspector.ObserveFocus) inspector.Events.WatchFocus(false);
                    suppressed = null;
                    continue;
                }
                var click = inspector.Events.TakeClick(next.Other);
                if (click.HasValue)
                {
                    if (active != null) Hide();
                    suppressed = Fields.Hit(next.Anchor, click) ? null : next;
                }
                if (active == null && (suppressed == null || !suppressed.Matches(next)))
                {
                    if (inspector.ObserveFocus)
                    {
                        inspector.Events.WatchFocus(true);
                        if (!inspector.Events.Watching || !next.Matches(inspector.Inspect())) continue;
                    }
                    active = new Request(inspector, next);
                    Show(next.Anchor, ++generation);
                }
                else if (active==null && inspector.ObserveFocus) inspector.Events.WatchFocus(false);
            }
        }
    }
}
