using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace FieldObserver
{
    // The only identity this binary can acquire is the child that it starts.
    internal sealed class Identity : IDisposable
    {
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint process);
        internal readonly Process Process;
        private readonly int pid;
        public bool Live { get { return !Process.HasExited && Process.Id==pid; } }
        public bool SameFamily(Identity other) { return ReferenceEquals(this,other); }

        internal Identity(string channel,string profile)
        {
            string root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\.."));
            string exe=Path.Combine(root,@"bin\compat\electron\dist\electron.exe");
            string script=Path.Combine(root,@"layers\main.js");
            if (!File.Exists(exe) || !File.Exists(script) ||
                FileVersionInfo.GetVersionInfo(exe).ProductVersion!="45.8.2") throw new FileNotFoundException();
            var start=new ProcessStartInfo {
                FileName=exe, Arguments="\""+script+"\"", WorkingDirectory=Path.GetDirectoryName(script),
                UseShellExecute=false
            };
            foreach (var key in new[] { "ELECTRON_RUN_AS_NODE", "ELECTRON_ENABLE_LOGGING", "NODE_OPTIONS",
                "NODE_PATH","ELECTRON_ENABLE_STACK_DUMPING","ELECTRON_NO_ATTACH_CONSOLE" })
                start.EnvironmentVariables.Remove(key);
            start.EnvironmentVariables["KAGIMIO_LAYER_PIPE"]=@"\\.\pipe\"+channel;
            start.EnvironmentVariables["KAGIMIO_LAYER_PROFILE"]=profile;
            Process=System.Diagnostics.Process.Start(start);
            pid=Process.Id;
            // No SetForegroundWindow, input simulation, focus request or retry.
            AllowSetForegroundWindow((uint)pid);
        }

        public void Dispose()
        {
            try {
                if (Live) {
                    Process.CloseMainWindow();
                    if (!Process.WaitForExit(2500) && Live) {
                        Process.Kill();
                        Process.WaitForExit(2500);
                    }
                }
            }
            finally { Process.Dispose(); }
        }
    }

    internal static class Runner
    {
        [DllImport("kernel32.dll", ExactSpelling=true)]
        private static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);

        private static NamedPipeServerStream Listen(string name)
        {
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using (var self=WindowsIdentity.GetCurrent()) {
                acl.AddAccessRule(new PipeAccessRule(self.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            }
            return new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,256,1024,acl);
        }

        // A fixed command, no labels, target handles, process IDs or arbitrary
        // requests. The pipe is a rendezvous, never a source of target identity.
        private static string Next(Stream input)
        {
            var token=new StringBuilder(6);
            while (token.Length<=6) {
                int b=input.ReadByte();
                if (b=='\n') return token.ToString();
                if (b<'A' || b>'Z') throw new InvalidDataException();
                token.Append((char)b);
            }
            throw new InvalidDataException();
        }

        private static int Run(NamedPipeServerStream pipe, Identity child)
        {
            int replies=0, ok=0;
            bool finished=false;
            var worker=new Thread(delegate() {
                try {
                    pipe.WaitForConnection();
                    uint actual;
                    if (!child.Live || !GetNamedPipeClientProcessId(pipe.SafePipeHandle,out actual) ||
                        actual!=child.Process.Id) throw new InvalidOperationException();
                    var probe=new Observation(child);
                    while (child.Live) {
                        string command=Next(pipe);
                        bool done=command=="DONE";
                        if (done ? replies<23 || ok<21 : command!="SAMPLE") throw new InvalidDataException();
                        string response=done ? "{\"status\":\"done\"}" : probe.Sample();
                        byte[] data=Encoding.ASCII.GetBytes(response+"\n");
                        pipe.Write(data,0,data.Length);
                        pipe.Flush();
                        if (done) { finished=true; return; }
                        replies++;
                        if (response.StartsWith("{\"status\":\"ok\",",StringComparison.Ordinal) ||
                            response.StartsWith("{\"status\":\"multiple\",",StringComparison.Ordinal)) ok++;
                    }
                }
                catch (Exception) { finished=false; }
            }) { IsBackground=true };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
            if (!child.Process.WaitForExit(180000)) {
                Console.Error.WriteLine("FAIL local Electron test timed out");
                return 1;
            }
            if (!worker.Join(1500) || !finished || replies<23 || ok<21) {
                Console.Error.WriteLine("FAIL local observation did not complete");
                return 1;
            }
            return child.Process.ExitCode;
        }

        // Remove only the new private profile created by this exact invocation.
        // Refuse links, junctions and paths outside the generated directory.
        private static void Clean(DirectoryInfo folder,string root)
        {
            if (!folder.Exists) return;
            if ((folder.Attributes & FileAttributes.ReparsePoint)!=0 ||
                !(folder.FullName+Path.DirectorySeparatorChar).StartsWith(root,StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            foreach (var entry in folder.GetFileSystemInfos()) {
                if ((entry.Attributes & FileAttributes.ReparsePoint)!=0 ||
                    !entry.FullName.StartsWith(root,StringComparison.OrdinalIgnoreCase)) throw new IOException();
                var sub=entry as DirectoryInfo;
                if (sub!=null) Clean(sub,root);
                else entry.Delete();
            }
            folder.Delete(false);
        }

        private static void RemoveProfile(string directory)
        {
            for (int n=0;n<16;n++) {
                try { Clean(new DirectoryInfo(directory),directory+Path.DirectorySeparatorChar); return; }
                catch (IOException) {}
                catch (UnauthorizedAccessException) {}
                Thread.Sleep(140);
            }
            Console.Error.WriteLine("FAIL isolated sample data could not be removed");
            throw new IOException();
        }

        public static int Main(string[] args)
        {
            if (args.Length!=0) return 2;
            try {
                var bin=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                if (!bin.Name.Equals("layers",StringComparison.OrdinalIgnoreCase) ||
                    !bin.Parent.Name.Equals("bin",StringComparison.OrdinalIgnoreCase) ||
                    ((bin.Attributes|bin.Parent.Attributes)&FileAttributes.ReparsePoint)!=0) return 2;
                string name="KagiMio-Layers-"+Guid.NewGuid().ToString("N");
                string profile=Path.GetFullPath(Path.Combine(bin.FullName,"isolated-"+Guid.NewGuid().ToString("N")));
                if (Directory.Exists(profile) || File.Exists(profile)) return 1;
                Directory.CreateDirectory(profile);
                try {
                    using (var pipe=Listen(name))
                    using (var child=new Identity(name,profile)) return Run(pipe,child);
                }
                finally { RemoveProfile(profile); }
            }
            catch (FileNotFoundException) { Console.Error.WriteLine("UNAVAILABLE local Electron 45.8.2 or sample"); return 2; }
            catch (Exception) { Console.Error.WriteLine("FAIL local test could not start"); return 1; }
        }
    }
}
