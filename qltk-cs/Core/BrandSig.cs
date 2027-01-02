using System;
using System.Text;

namespace ModX.AutoSkh.Core
{
    /// <summary>
    /// Exact FNV-1a 64-bit session signature matching swarm-rs/src/ipc.rs & client-rs.
    /// </summary>
    public static class BrandSig
    {
        public const string BrandTitle = "MOD X";
        public const string BrandTeam = "H TEAM";
        public const string BrandKey = "HX9#2026!HTEAM@MODX";
        public const string AppVersion = "2.7.1";
        public const string WindowTitle = "MOD X · H TEAM — Auto Up SKH v2.7.1 (Native C# Win2012+)";

        public static string ComputeSessionSig(string accountId)
        {
            string s = BrandTitle + ":" + BrandTeam + ":" + BrandKey + ":C:" + (accountId ?? "").Trim();
            ulong h = 14695981039346656037UL;
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 1099511628211UL;
            }
            return h.ToString("x16");
        }

        public static bool VerifySessionSig(string accountId, string sig)
        {
            if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(sig)) return false;
            return string.Equals(ComputeSessionSig(accountId), sig.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
