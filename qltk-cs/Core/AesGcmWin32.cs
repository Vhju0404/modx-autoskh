using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ModX.AutoSkh.Core
{
    /// <summary>
    /// Native Win32 CNG (bcrypt.dll) AES-256-GCM — 100% compatible with Go's crypto/aes + cipher.NewGCM
    /// (Base64(nonce[12] || ciphertext[N] || tag[16])) and runs natively on Win 7 / Win Server 2012 R2 / Win 10 / Win 11.
    /// </summary>
    public sealed class AesGcmWin32 : IDisposable
    {
        private const string BCRYPT_AES_ALGORITHM = "AES";
        private const string BCRYPT_CHAINING_MODE = "ChainingMode";
        private const string BCRYPT_CHAIN_MODE_GCM = "ChainingModeGCM";
        private const int NonceSize = 12;
        private const int TagSize = 16;

        [StructLayout(LayoutKind.Sequential)]
        private struct BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO
        {
            public int cbSize;
            public int dwInfoVersion;
            public IntPtr pbNonce;
            public int cbNonce;
            public IntPtr pbAuthData;
            public int cbAuthData;
            public IntPtr pbTag;
            public int cbTag;
            public IntPtr pbMacContext;
            public int cbMacContext;
            public int cbAAD;
            public long cbData;
            public int dwFlags;
        }

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        private static extern int BCryptOpenAlgorithmProvider(out IntPtr phAlgorithm, string pszAlgId, string pszImplementation, uint dwFlags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptCloseAlgorithmProvider(IntPtr hAlgorithm, uint dwFlags);

        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
        private static extern int BCryptSetProperty(IntPtr hObject, string pszProperty, byte[] pbInput, int cbInput, uint dwFlags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptGenerateSymmetricKey(IntPtr hAlgorithm, out IntPtr phKey, IntPtr pbKeyObject, int cbKeyObject, byte[] pbSecret, int cbSecret, uint dwFlags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptDestroyKey(IntPtr hKey);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptEncrypt(
            IntPtr hKey,
            byte[] pbInput, int cbInput,
            ref BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO pPaddingInfo,
            byte[] pbIV, int cbIV,
            byte[] pbOutput, int cbOutput,
            out int pcbResult, uint dwFlags);

        [DllImport("bcrypt.dll")]
        private static extern int BCryptDecrypt(
            IntPtr hKey,
            byte[] pbInput, int cbInput,
            ref BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO pPaddingInfo,
            byte[] pbIV, int cbIV,
            byte[] pbOutput, int cbOutput,
            out int pcbResult, uint dwFlags);

        private readonly byte[] _key;

        public AesGcmWin32(byte[] key32)
        {
            if (key32 == null || key32.Length != 32)
                throw new ArgumentException("AES-256 key must be 32 bytes.");
            _key = new byte[32];
            Buffer.BlockCopy(key32, 0, _key, 0, 32);
        }

        public static byte[] GenerateRandomKey32()
        {
            var key = new byte[32];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(key);
            return key;
        }

        public string EncryptString(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] pt = Encoding.UTF8.GetBytes(plain);
            byte[] nonce = new byte[NonceSize];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(nonce);

            byte[] ct = new byte[pt.Length];
            byte[] tag = new byte[TagSize];

            IntPtr hAlg = IntPtr.Zero;
            IntPtr hKey = IntPtr.Zero;
            GCHandle hNonce = GCHandle.Alloc(nonce, GCHandleType.Pinned);
            GCHandle hTag = GCHandle.Alloc(tag, GCHandleType.Pinned);
            try
            {
                OpenKey(out hAlg, out hKey);
                var info = new BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO
                {
                    cbSize = Marshal.SizeOf(typeof(BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO)),
                    dwInfoVersion = 1,
                    pbNonce = hNonce.AddrOfPinnedObject(),
                    cbNonce = nonce.Length,
                    pbTag = hTag.AddrOfPinnedObject(),
                    cbTag = tag.Length
                };
                int outLen;
                int st = BCryptEncrypt(hKey, pt, pt.Length, ref info, null, 0, ct, ct.Length, out outLen, 0);
                if (st != 0) throw new CryptographicException("BCryptEncrypt failed: 0x" + st.ToString("X8"));

                byte[] packed = new byte[NonceSize + outLen + TagSize];
                Buffer.BlockCopy(nonce, 0, packed, 0, NonceSize);
                Buffer.BlockCopy(ct, 0, packed, NonceSize, outLen);
                Buffer.BlockCopy(tag, 0, packed, NonceSize + outLen, TagSize);
                return Convert.ToBase64String(packed);
            }
            finally
            {
                hNonce.Free();
                hTag.Free();
                if (hKey != IntPtr.Zero) BCryptDestroyKey(hKey);
                if (hAlg != IntPtr.Zero) BCryptCloseAlgorithmProvider(hAlg, 0);
            }
        }

        public string DecryptString(string base64Cipher)
        {
            if (string.IsNullOrEmpty(base64Cipher)) return "";
            byte[] raw = Convert.FromBase64String(base64Cipher);
            if (raw.Length < NonceSize + TagSize)
                throw new CryptographicException("Ciphertext quá ngắn.");

            byte[] nonce = new byte[NonceSize];
            int ctLen = raw.Length - NonceSize - TagSize;
            byte[] ct = new byte[ctLen];
            byte[] tag = new byte[TagSize];
            Buffer.BlockCopy(raw, 0, nonce, 0, NonceSize);
            if (ctLen > 0) Buffer.BlockCopy(raw, NonceSize, ct, 0, ctLen);
            Buffer.BlockCopy(raw, NonceSize + ctLen, tag, 0, TagSize);

            byte[] pt = new byte[ctLen];
            IntPtr hAlg = IntPtr.Zero;
            IntPtr hKey = IntPtr.Zero;
            GCHandle hNonce = GCHandle.Alloc(nonce, GCHandleType.Pinned);
            GCHandle hTag = GCHandle.Alloc(tag, GCHandleType.Pinned);
            try
            {
                OpenKey(out hAlg, out hKey);
                var info = new BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO
                {
                    cbSize = Marshal.SizeOf(typeof(BCRYPT_AUTHENTICATED_CIPHER_MODE_INFO)),
                    dwInfoVersion = 1,
                    pbNonce = hNonce.AddrOfPinnedObject(),
                    cbNonce = nonce.Length,
                    pbTag = hTag.AddrOfPinnedObject(),
                    cbTag = tag.Length
                };
                int outLen;
                int st = BCryptDecrypt(hKey, ct, ct.Length, ref info, null, 0, pt, pt.Length, out outLen, 0);
                if (st != 0) throw new CryptographicException("BCryptDecrypt failed: 0x" + st.ToString("X8"));
                return Encoding.UTF8.GetString(pt, 0, outLen);
            }
            finally
            {
                hNonce.Free();
                hTag.Free();
                if (hKey != IntPtr.Zero) BCryptDestroyKey(hKey);
                if (hAlg != IntPtr.Zero) BCryptCloseAlgorithmProvider(hAlg, 0);
            }
        }

        private void OpenKey(out IntPtr hAlg, out IntPtr hKey)
        {
            int st = BCryptOpenAlgorithmProvider(out hAlg, BCRYPT_AES_ALGORITHM, null, 0);
            if (st != 0) throw new CryptographicException("BCryptOpenAlgorithmProvider failed: 0x" + st.ToString("X8"));

            byte[] modeBytes = Encoding.Unicode.GetBytes(BCRYPT_CHAIN_MODE_GCM + "\0");
            st = BCryptSetProperty(hAlg, BCRYPT_CHAINING_MODE, modeBytes, modeBytes.Length, 0);
            if (st != 0)
            {
                BCryptCloseAlgorithmProvider(hAlg, 0);
                hAlg = IntPtr.Zero;
                throw new CryptographicException("BCryptSetProperty GCM failed: 0x" + st.ToString("X8"));
            }

            st = BCryptGenerateSymmetricKey(hAlg, out hKey, IntPtr.Zero, 0, _key, _key.Length, 0);
            if (st != 0)
            {
                BCryptCloseAlgorithmProvider(hAlg, 0);
                hAlg = IntPtr.Zero;
                throw new CryptographicException("BCryptGenerateSymmetricKey failed: 0x" + st.ToString("X8"));
            }
        }

        public void Dispose()
        {
            Array.Clear(_key, 0, _key.Length);
        }
    }
}
