using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    internal static class NativeAbiFingerprint
    {
        internal static string Compute(string domain, IEnumerable<string> values)
        {
            if (string.IsNullOrWhiteSpace(domain))
                throw new ArgumentException("Fingerprint domain is required.", nameof(domain));
            if (values == null)
                throw new ArgumentNullException(nameof(values));
            string canonical = domain + "\n" + string.Join("\n", values);
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(canonical))
                .Select(value => value.ToString("x2")));
        }

        internal static string FileSha256(string path)
        {
            using var stream = System.IO.File.OpenRead(path);
            using var sha = SHA256.Create();
            return string.Concat(sha.ComputeHash(stream)
                .Select(value => value.ToString("x2")));
        }
    }
}
