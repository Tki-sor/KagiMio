using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FieldObserver
{
    // Query the process image path without opening a process for VM access.
    internal sealed class Identity : IDisposable
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern SafeWaitHandle OpenProcess(uint rights, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeWaitHandle handle, uint flags,
                                                              StringBuilder path, ref int size);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint timeout);

        private readonly SafeWaitHandle handle;
        private readonly Identity owner;
        public readonly Process Process;
        public readonly string Image;
        public readonly string Version;
        public readonly string Signer;

        public bool Live {
            get {
                return WaitForSingleObject(handle, 0) == 258 && (owner == null || owner.Live);
            }
        }

        // Discovery already enforces one session and a single publisher for each product.
        // Only an identical main image (or its attested Steam helper) joins this family.
        public bool SameFamily(Identity peer)
        {
            return Live && peer.Live && Version != "0.0.0.0" && peer.Version == Version &&
                String.Equals((owner ?? this).Image, (peer.owner ?? peer).Image, StringComparison.OrdinalIgnoreCase);
        }

        private Identity(Process process, SafeWaitHandle handle, string image, string version, string signer, Identity owner)
        {
            this.handle = handle;
            this.owner = owner;
            Process = process;
            Image = image;
            Version = version;
            Signer = signer;
        }

        public static Identity Verify(Process process, Product product, string executable, Identity owner)
        {
            if (owner != null && (!owner.Live || owner.Process.SessionId != process.SessionId)) return null;
            const uint queryLimited = 0x1000, synchronize = 0x100000;
            SafeWaitHandle handle = OpenProcess(queryLimited | synchronize, false, process.Id);
            try {
                if (handle.IsInvalid) return null;
                int size = 32768;
                var buffer = new StringBuilder(size);
                if (!QueryFullProcessImageName(handle, 0, buffer, ref size)) return null;
                string path = buffer.ToString();
                if (path.Length < 4 || path[1] != ':' || path[2] != '\\' ||
                    new DriveInfo(path.Substring(0, 3)).DriveType != DriveType.Fixed ||
                    !String.Equals(Path.GetFileName(path), executable + ".exe", StringComparison.OrdinalIgnoreCase))
                    return null;

                string signer = Authenticode.Publisher(path);
                if (signer == null) return null;
                var info = FileVersionInfo.GetVersionInfo(path);
                string version = String.Format("{0}.{1}.{2}.{3}", info.FileMajorPart, info.FileMinorPart,
                                               info.FileBuildPart, info.FilePrivatePart);
                if (!Policy.Accept(product, path, signer, info.ProductName, info.OriginalFilename,
                                   owner == null ? null : owner.Image, version,
                                   owner == null ? null : owner.Version)) return null;
                var identity = new Identity(process, handle, path, version, signer, owner);
                if (!identity.Live) return null;
                handle = null;
                return identity;
            } finally {
                if (handle != null) handle.Dispose();
            }
        }

        public void Dispose() { handle.Dispose(); Process.Dispose(); }
    }

    internal static class Authenticode
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FileData
        {
            public uint Size;
            public IntPtr Path, Handle, KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint Size;
            public IntPtr CallbackData, ClientData;
            public uint UI, Revocation, Choice;
            public IntPtr File;
            public uint Action;
            public IntPtr State, UrlReference;
            public uint Flags, Context;
            public IntPtr SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, bool counter, uint sub);
        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint index);

        public static string Publisher(string path)
        {
            var policy = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            const uint noUI = 2, useFile = 1, verify = 1, close = 2;
            const uint cacheOnlyUrlRetrieval = 0x1000, noOnlineRevocation = 0x10;
            var file = new FileData { Size = (uint)Marshal.SizeOf(typeof(FileData)) };
            var trust = new TrustData {
                Size = (uint)Marshal.SizeOf(typeof(TrustData)), UI = noUI, Choice = useFile,
                Action = verify, Flags = cacheOnlyUrlRetrieval | noOnlineRevocation
            };
            try {
                file.Path = Marshal.StringToCoTaskMemUni(path);
                trust.File = Marshal.AllocCoTaskMem((int)file.Size);
                Marshal.StructureToPtr(file, trust.File, false);
                if (WinVerifyTrust(new IntPtr(-1), ref policy, ref trust) != 0) return null;
                IntPtr provider = WTHelperProvDataFromStateData(trust.State);
                if (provider == IntPtr.Zero) return null;
                IntPtr signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
                if (signer == IntPtr.Zero) return null;
                IntPtr cert = WTHelperGetProvCertFromChain(signer, 0);
                if (cert == IntPtr.Zero) return null;
                // CRYPT_PROVIDER_CERT begins with a DWORD size followed by an aligned PCCERT_CONTEXT.
                IntPtr context = Marshal.ReadIntPtr(cert, IntPtr.Size);
                if (context == IntPtr.Zero) return null;
                using (var certificate = new X509Certificate2(context))
                    return certificate.GetNameInfo(X509NameType.SimpleName, false);
            } finally {
                if (trust.State != IntPtr.Zero) {
                    trust.Action = close;
                    WinVerifyTrust(new IntPtr(-1), ref policy, ref trust);
                }
                Marshal.FreeCoTaskMem(trust.File);
                Marshal.FreeCoTaskMem(file.Path);
            }
        }
    }
}
