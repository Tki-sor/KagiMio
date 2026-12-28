using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace FieldObserver
{
    // Port interface for L4 protected clipboard writes.
    // Automated tests inject FakeClipboardSink so the real Windows clipboard is never touched.
    internal interface IClipboardSink
    {
        bool WriteProtected(string text, uint excludeMonitorFormatId, uint excludeHistoryFormatId, out uint sequenceNumber);
        bool Clear();
        uint GetSequenceNumber();
    }

    // Read-only Windows clipboard exclusion format ID registration.
    // Calling RegisterClipboardFormatW never reads or mutates clipboard contents.
    internal static class ClipboardExclusionFormats
    {
        public const string ExcludeMonitorName = "ExcludeClipboardContentFromMonitorProcessing";
        public const string CanIncludeInHistoryName = "CanIncludeInClipboardHistory";

        [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint RegisterClipboardFormatW(string formatName);

        public static bool Register(out uint excludeMonitorFormatId, out uint excludeHistoryFormatId)
        {
            excludeMonitorFormatId = RegisterClipboardFormatW(ExcludeMonitorName);
            excludeHistoryFormatId = RegisterClipboardFormatW(CanIncludeInHistoryName);
            return excludeMonitorFormatId != 0u && excludeHistoryFormatId != 0u;
        }
    }

    // Real Win32 protected clipboard sink for future explicit user-initiated L4 UI.
    // Compiled and verified for Win32/C# 5 correctness; NEVER invoked by automated tests.
    internal sealed class Win32ProtectedClipboardSink : IClipboardSink
    {
        private const uint CfUnicodeText = 13u;
        private const uint GmemMoveable = 0x0002u;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        private static bool SetBytes(uint format, byte[] data)
        {
            IntPtr hMem = GlobalAlloc(GmemMoveable, new UIntPtr((uint)data.Length));
            if (hMem == IntPtr.Zero) return false;
            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero) {
                GlobalFree(hMem);
                return false;
            }
            bool copied = false;
            try {
                Marshal.Copy(data, 0, ptr, data.Length);
                copied = true;
            } finally {
                GlobalUnlock(hMem);
                if (!copied) GlobalFree(hMem);
            }
            if (SetClipboardData(format, hMem) == IntPtr.Zero) {
                GlobalFree(hMem);
                return false;
            }
            return true;
        }

        private static bool SetDwordZero(uint format)
        {
            return SetBytes(format, new byte[] { 0, 0, 0, 0 });
        }

        public bool WriteProtected(string text, uint excludeMonitorFormatId, uint excludeHistoryFormatId, out uint sequenceNumber)
        {
            sequenceNumber = 0u;
            if (text == null || excludeMonitorFormatId == 0u || excludeHistoryFormatId == 0u) return false;
            if (!OpenClipboard(IntPtr.Zero)) return false;
            bool committed = false;
            try {
                if (!EmptyClipboard()) return false;
                if (!SetDwordZero(excludeMonitorFormatId)) return false;
                if (!SetDwordZero(excludeHistoryFormatId)) return false;
                byte[] utf16 = Encoding.Unicode.GetBytes(text + "\0");
                if (!SetBytes(CfUnicodeText, utf16)) return false;
                sequenceNumber = GetClipboardSequenceNumber();
                committed = true;
                return true;
            } finally {
                if (!committed) EmptyClipboard();
                CloseClipboard();
            }
        }

        public bool Clear()
        {
            if (!OpenClipboard(IntPtr.Zero)) return false;
            try {
                return EmptyClipboard();
            } finally {
                CloseClipboard();
            }
        }

        public uint GetSequenceNumber()
        {
            return GetClipboardSequenceNumber();
        }
    }

    // In-memory test sink used by TestQQLab.cmd. Never touches the OS clipboard.
    internal sealed class FakeClipboardSink : IClipboardSink
    {
        private uint sequence;

        public FakeClipboardSink(uint initialSequence)
        {
            sequence = initialSequence;
        }

        public string CurrentText { get; private set; }
        public uint LastExcludeMonitorFormatId { get; private set; }
        public uint LastExcludeHistoryFormatId { get; private set; }
        public uint? LastExcludeMonitorValue { get; private set; }
        public uint? LastExcludeHistoryValue { get; private set; }
        public int WriteCount { get; private set; }
        public int ClearCount { get; private set; }

        public bool WriteProtected(string text, uint excludeMonitorFormatId, uint excludeHistoryFormatId, out uint sequenceNumber)
        {
            sequenceNumber = sequence;
            if (text == null || excludeMonitorFormatId == 0u || excludeHistoryFormatId == 0u) return false;
            CurrentText = text;
            LastExcludeMonitorFormatId = excludeMonitorFormatId;
            LastExcludeHistoryFormatId = excludeHistoryFormatId;
            LastExcludeMonitorValue = 0u;
            LastExcludeHistoryValue = 0u;
            sequence++;
            WriteCount++;
            sequenceNumber = sequence;
            return true;
        }

        public bool Clear()
        {
            CurrentText = null;
            LastExcludeMonitorValue = null;
            LastExcludeHistoryValue = null;
            sequence++;
            ClearCount++;
            return true;
        }

        public uint GetSequenceNumber()
        {
            return sequence;
        }

        public void SimulateExternalCopy(string externalText)
        {
            CurrentText = externalText;
            LastExcludeMonitorFormatId = 0u;
            LastExcludeHistoryFormatId = 0u;
            LastExcludeMonitorValue = null;
            LastExcludeHistoryValue = null;
            sequence++;
        }
    }

    // Local mock vault entry for offline L4 verification only.
    internal sealed class MockVaultEntry
    {
        public string Id { get; set; }
        public string Alias { get; set; }
        public string MaskedAccount { get; set; }
        public Product AppProduct { get; set; }
        public string FictionalSecret { get; set; }
    }

    // Display-only candidate projection. Intentionally omits FictionalSecret.
    internal sealed class L4Candidate
    {
        public string Id { get; set; }
        public string Alias { get; set; }
        public string MaskedAccount { get; set; }
        public Product AppProduct { get; set; }
    }

    // L4 Safe Degradation & Protected Clipboard Assist session.
    // Strictly blocks all candidates and copies on Layer4Action.Deny,
    // isolates candidates by verified Product (Layer 1), releases fictional secrets
    // only on explicit user-initiated RequestProtectedCopy, and NEVER auto-fills.
    internal sealed class L4AssistSession
    {
        private readonly FourLayerAssessment assessment;
        private readonly Product verifiedProduct;
        private readonly MockVaultEntry[] vaultEntries;
        private readonly IClipboardSink clipboard;
        private bool hasLastSeq;
        private uint lastSeq;

        public L4AssistSession(FourLayerAssessment assessment, Product verifiedProduct,
                               MockVaultEntry[] vaultEntries, IClipboardSink clipboard)
        {
            this.assessment = assessment;
            this.verifiedProduct = verifiedProduct;
            this.vaultEntries = vaultEntries ?? new MockVaultEntry[0];
            this.clipboard = clipboard;
        }

        // L4 NEVER performs auto-fill writes.
        public int AutoFillWrites { get { return 0; } }
        public int ProtectedCopyCount { get; private set; }
        public int ClearCount { get; private set; }
        public int SkippedClearOnExternalChangeCount { get; private set; }
        public uint ExcludeMonitorFormatId { get; private set; }
        public uint ExcludeHistoryFormatId { get; private set; }
        public uint LastSequenceNumber { get { return lastSeq; } }
        public bool HasActiveCopy { get { return hasLastSeq; } }

        private bool IsDegradedAssistAllowed()
        {
            return assessment != null && assessment.Layer4 == Layer4Action.DegradeToL4ProtectedAssist;
        }

        public IList<L4Candidate> GetCandidates()
        {
            var result = new List<L4Candidate>();
            if (!IsDegradedAssistAllowed()) return result;
            for (int i = 0; i < vaultEntries.Length; i++) {
                var entry = vaultEntries[i];
                if (entry == null || entry.AppProduct != verifiedProduct) continue;
                result.Add(new L4Candidate {
                    Id = entry.Id,
                    Alias = entry.Alias,
                    MaskedAccount = entry.MaskedAccount,
                    AppProduct = entry.AppProduct
                });
            }
            return result;
        }

        public bool RequestProtectedCopy(string entryId)
        {
            if (!IsDegradedAssistAllowed() || String.IsNullOrEmpty(entryId) || clipboard == null)
                return false;

            MockVaultEntry matched = null;
            for (int i = 0; i < vaultEntries.Length; i++) {
                var entry = vaultEntries[i];
                if (entry != null &&
                    entry.AppProduct == verifiedProduct &&
                    String.Equals(entry.Id, entryId, StringComparison.Ordinal)) {
                    matched = entry;
                    break;
                }
            }
            if (matched == null || String.IsNullOrEmpty(matched.FictionalSecret)) return false;

            uint monFmt, histFmt;
            if (!ClipboardExclusionFormats.Register(out monFmt, out histFmt)) return false;
            ExcludeMonitorFormatId = monFmt;
            ExcludeHistoryFormatId = histFmt;

            uint seq;
            if (!clipboard.WriteProtected(matched.FictionalSecret, monFmt, histFmt, out seq))
                return false;

            lastSeq = seq;
            hasLastSeq = true;
            ProtectedCopyCount++;
            return true;
        }

        public bool ClearIfUnchanged()
        {
            if (!hasLastSeq || clipboard == null) return false;
            uint current = clipboard.GetSequenceNumber();
            if (current != lastSeq) {
                hasLastSeq = false;
                SkippedClearOnExternalChangeCount++;
                return false;
            }
            bool cleared = clipboard.Clear();
            hasLastSeq = false;
            if (cleared) ClearCount++;
            return cleared;
        }
    }
}
