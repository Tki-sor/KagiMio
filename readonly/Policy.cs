using System;
using System.IO;

namespace FieldObserver
{
    internal enum Product { QQ, WeChat, Steam }
    internal enum Finding { Empty, Ordinary, PasswordOnly, PossiblePair, Unresolved }

    internal static class Policy
    {
        public const string Tencent = "Tencent Technology (Shenzhen) Company Limited";
        public const string Valve = "Valve Corp.";

        public static string[] Executables(Product product)
        {
            switch (product) {
                case Product.QQ: return new[] { "QQ" };
                case Product.WeChat: return new[] { "WeChat", "Weixin" };
                case Product.Steam: return new[] { "steam", "steamwebhelper" };
                default: throw new ArgumentOutOfRangeException("product");
            }
        }

        private static bool Equal(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // Caller supplies the signer of the successfully verified file, never a process display name.
        public static bool Accept(Product product, string path, string signer, string label,
                                  string originalFile, string trustedSteam, string version = null,
                                  string steamVersion = null)
        {
            string file = Path.GetFileName(path);
            if (!String.IsNullOrEmpty(originalFile) && !Equal(originalFile, file)) return false;
            switch (product) {
                case Product.QQ:
                    return signer == Tencent && Equal(file, "QQ.exe") && label == "QQ";
                case Product.WeChat:
                    return signer == Tencent && (Equal(file, "WeChat.exe") || Equal(file, "Weixin.exe"))
                        && (label == "微信" || label == "WeChat" || label == "Weixin");
                case Product.Steam:
                    if (signer != Valve || !Equal(originalFile, file)) return false;
                    if (Equal(file, "steam.exe")) return label == "Steam";
                    if (trustedSteam == null || !Equal(Path.GetFileName(trustedSteam), "steam.exe")
                        || label != "Steam Client WebHelper" || String.IsNullOrEmpty(version)
                        || version == "0.0.0.0" || version != steamVersion) return false;
                    string root = Path.GetDirectoryName(trustedSteam);
                    return Equal(path, Path.Combine(root, @"bin\cef\cef.win64\steamwebhelper.exe"))
                        || Equal(path, Path.Combine(root, @"bin\cef\cef.win7x64\steamwebhelper.exe"))
                        || Equal(path, Path.Combine(root, @"bin\cef\cef.win7\steamwebhelper.exe"));
                default: return false;
            }
        }
    }

    // Aggregate booleans only. A standard edit plus a password edit cannot establish login semantics.
    internal sealed class Counts
    {
        public int Edits, Passwords, Focusable, Writable, Focused, FocusedPasswords, Uncertain;
        public int Fields, Ordinary, LegacyProtected, LegacyOnly, UnknownKind, Hidden, UnknownVisibility, PeerFields;
        public int Documents, DocumentHidden, DocumentUnknown;
        public FocusEvidence Focus { get; set; }
        public FocusKey Key { get; set; }
        public FocusShape Shape { get; set; }
        public GroupEvidence Group { get; set; }
        public int LegacyUnknown { get; private set; }
        public bool Foreground { get; set; }
        public bool HasChildren { get; set; }
        private int eligible;

        public void Document(bool? offscreen)
        {
            if (offscreen == true) DocumentHidden++;
            else if (offscreen == false) Documents++;
            else DocumentUnknown++;
        }

        public void Add(bool? offscreen, bool? password, bool? focusable, bool? focused,
                        bool? enabled, bool? valueAvailable, bool? readOnly,
                        bool edit = true, bool? legacy = false, bool peer = false)
        {
            if (!edit && password != true && legacy != true) return;
            if (offscreen == true) { Hidden++; return; }
            if (!offscreen.HasValue) { UnknownVisibility++; return; }
            Fields++;
            if (peer) PeerFields++;
            if (edit) Edits++;
            if (password == true) Passwords++;
            if (!legacy.HasValue) LegacyUnknown++;
            if (legacy == true) LegacyProtected++;
            if (password != true && legacy == true) LegacyOnly++;
            else if (password != true && (password == null || legacy == null)) UnknownKind++;
            else if (password == false) Ordinary++;
            if (focusable == true) Focusable++;
            if (focused == true) {
                Focused++;
                if (password == true) FocusedPasswords++;
            }
            if (!password.HasValue || !legacy.HasValue || !focusable.HasValue || !focused.HasValue || !enabled.HasValue ||
                !valueAvailable.HasValue || (valueAvailable == true && !readOnly.HasValue)) Uncertain++;
            if (enabled == true && valueAvailable == true && readOnly == false) {
                Writable++;
                if (focusable == true) eligible++;
            }
        }

        public Finding Result {
            get {
                if (Uncertain > 0 || UnknownVisibility > 0 || Focused > 1 || LegacyOnly > 0 || Fields != Edits)
                    return Finding.Unresolved;
                if (Edits == 0) return Finding.Empty;
                if (Passwords == 0) return Finding.Ordinary;
                if (Passwords == 1 && Edits == 1) return Finding.PasswordOnly;
                if (Passwords == 1 && Edits == 2 && eligible == 2) return Finding.PossiblePair;
                return Finding.Unresolved;
            }
        }
    }
}
