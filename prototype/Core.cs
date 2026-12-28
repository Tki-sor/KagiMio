using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;

namespace KagiMio
{
    // Only metadata crosses this port. There is deliberately no field read API.
    internal interface IFillTarget
    {
        TargetFrame Inspect();
        bool FocusUser(TargetFrame expected, Func<bool> withinDeadline);
        bool Write(TargetFrame expected, bool password, string value, Func<bool> withinDeadline);
    }

    internal sealed class TargetFrame
    {
        public Rect Anchor { get { return PasswordFocused ? passBounds : userBounds; } }
        public readonly bool PasswordFocused;
        public readonly IntPtr Interaction;
        private readonly int[] userId, passId;

        private readonly Rect userBounds, passBounds;

        public TargetFrame(Rect username, Rect password, bool passwordFocused, IntPtr interaction,
                           int[] user, int[] pass)
        {
            userBounds = username;
            passBounds = password;
            PasswordFocused = passwordFocused;
            Interaction = interaction;
            userId = user;
            passId = pass;
        }

        private bool SameControls(TargetFrame other)
        {
            return other != null && other.userBounds == userBounds && other.passBounds == passBounds &&
                other.userId.SequenceEqual(userId) && other.passId.SequenceEqual(passId);
        }

        public bool Matches(TargetFrame other)
        {
            return SameControls(other) && other.Interaction == Interaction &&
                other.PasswordFocused == PasswordFocused;
        }

        public bool SingleTransferTo(TargetFrame other, bool password)
        {
            return SameControls(other) && PasswordFocused != password &&
                other.PasswordFocused == password && other.Interaction.ToInt64() == Interaction.ToInt64() + 1;
        }
    }

    internal static class DemoVault
    {
        public static string[] Names(bool english)
        {
            return english ? new[] { "Mio", "Sora", "Rin" } : new[] { "澪", "空", "凛" };
        }

        public static string[] Logins()
        {
            return new[] { "mio@example.test", "sora@example.test", "rin@example.test" };
        }

        public static string Password(int index)
        {
            // Fixed, nonfunctional test vectors. Never replace these with real credentials.
            switch (index)
            {
                case 0: return "Mio!Demo-01";
                case 1: return "Sora!Demo-02";
                case 2: return "Rin!Demo-03";
                default: throw new ArgumentOutOfRangeException("index");
            }
        }
    }

    // The worker owns one request at a time. Cancellation, rejection and partial writes
    // consume it too. No fallback to keyboard input and no automatic retry.
    internal sealed class FillRequest
    {
        private readonly IFillTarget target;
        public readonly TargetFrame Frame;
        private readonly Stopwatch lifetime = Stopwatch.StartNew();
        private readonly int limitMs;
        private bool consumed;
        public IntPtr LastInteraction { get; private set; }

        public FillRequest(IFillTarget target, TargetFrame frame, int limitMs = 30000)
        {
            this.target = target;
            Frame = frame;
            LastInteraction = frame.Interaction;
            this.limitMs = limitMs;
        }

        private bool WithinDeadline() { return lifetime.ElapsedMilliseconds < limitMs; }
        public bool Fresh { get { return !consumed && WithinDeadline(); } }

        public bool Choose(int index)
        {
            if (!Fresh) return false;
            consumed = true;
            string[] logins = DemoVault.Logins();
            if (index < 0 || index >= logins.Length) return false;
            TargetFrame current = Frame;
            if (Frame.PasswordFocused)
            {
                // Make the transition to the verified username explicit. The two
                // controls must be unchanged, with exactly one new focus event.
                if (!target.FocusUser(Frame, WithinDeadline)) return false;
                current = target.Inspect();
                if (!Frame.SingleTransferTo(current, false)) return false;
                LastInteraction = current.Interaction;
            }
            if (!target.Write(current, false, logins[index], WithinDeadline)) return false;
            // A focus change triggered by the first write must block the second.
            if (!WithinDeadline() || !target.Write(current, true, DemoVault.Password(index), WithinDeadline))
                return false;
            // SetValue may focus its own destination. Never try to move focus back.
            var after = target.Inspect();
            if (!current.Matches(after) && !current.SingleTransferTo(after, true)) return false;
            LastInteraction = after.Interaction;
            return true;
        }
    }
}
