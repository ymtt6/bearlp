using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace bearlp
{
    internal static class BarcodeLibrary
    {
        private static readonly object Gate = new object();
        private static Assembly loaded;
        internal static void EnsureLoaded()
        {
            lock (Gate) {
                if (loaded != null) return;
                using (var stream = typeof(BarcodeLibrary).Assembly.GetManifestResourceStream("bearlp.ThirdParty.zxing.dll")) {
                    if (stream == null || stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("扩展条码组件缺失，请使用完整的新版程序。");
                    using (var memory = new MemoryStream()) {
                        stream.CopyTo(memory); byte[] bytes = memory.ToArray();
                        using (var hash = SHA256.Create())
                            if (BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "") != "643A5A3DB0AE02998B507BEB82DBC362A2D5593B429963DB17EB78089AABB95A")
                                throw new InvalidDataException("扩展条码组件校验失败，请重新取得可信安装包。");
                        loaded = Assembly.Load(bytes);
                        AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
                            string.Equals(request.Name, loaded.FullName, StringComparison.Ordinal) ? loaded : null;
                    }
                }
            }
        }
    }
}
