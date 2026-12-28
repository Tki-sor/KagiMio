using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace FieldObserver
{
    internal static class Observer
    {
        public static Report Read(Product product, FocusPolicy diagnostic = null, Stopwatch clock = null)
        {
            if (diagnostic != null && (product != Product.QQ || clock == null))
                throw new ArgumentException();
            var report = new Report();
            var verified = new List<Identity>();
            int session;
            using (var self = Process.GetCurrentProcess()) session = self.SessionId;
            try {
                foreach (string image in Policy.Executables(product)) {
                    bool helper = image == "steamwebhelper";
                    Identity owner = helper ? verified.Find(x => x.Live) : null;
                    if (helper && owner == null) continue;
                    foreach (Process candidate in Process.GetProcessesByName(image)) {
                        Identity id = null;
                        try {
                            if (candidate.SessionId != session) continue;
                            report.Running = true;
                            id = Identity.Verify(candidate, product, image, owner);
                            if (id == null) { report.Rejected = true; continue; }
                            verified.Add(id);
                            if (!helper && !report.Versions.Contains(id.Version)) report.Versions.Add(id.Version);
                        } catch (Exception) { report.Partial = true; }
                        finally { if (id == null) candidate.Dispose(); }
                    }
                }
                if (diagnostic != null) {
                    WindowReader.InspectBound(verified, report, diagnostic, clock);
                    return report;
                }
                foreach (var id in verified) {
                    try { WindowReader.InspectWindows(id, verified, report); }
                    catch (Exception) { report.Partial = true; }
                }
                return report;
            } finally {
                foreach (var id in verified) id.Dispose();
            }
        }
    }
}
