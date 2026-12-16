using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveCaptionsTranslator.utils
{
    public static class SecretProtector
    {
        private const string Prefix = "dpapi:";
        private const int CryptProtectUiForbidden = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public nint pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string? szDataDescr,
            nint pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            nint ppszDataDescr,
            nint pOptionalEntropy,
            nint pvReserved,
            nint pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern nint LocalFree(nint hMem);

        public static string Protect(string? plainText)
        {
            if (string.IsNullOrEmpty(plainText))
                return string.Empty;
            if (plainText.StartsWith(Prefix, StringComparison.Ordinal))
                return plainText;

            byte[] inputBytes = Encoding.UTF8.GetBytes(plainText);
            var inBlob = new DataBlob { cbData = inputBytes.Length, pbData = Marshal.AllocHGlobal(inputBytes.Length) };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(inputBytes, 0, inBlob.pbData, inputBytes.Length);
                if (!CryptProtectData(ref inBlob, null, nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
                {
                    AppError.LogWarn("SecretProtector.Protect",
                        $"DPAPI CryptProtectData failed (Win32={Marshal.GetLastWin32Error()}); falling back to unprotected value.");
                    return plainText;
                }

                var protectedBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
                return Prefix + Convert.ToBase64String(protectedBytes);
            }
            catch (Exception ex)
            {
                AppError.Log("SecretProtector.Protect", ex);
                return plainText;
            }
            finally
            {
                if (inBlob.pbData != nint.Zero)
                    Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != nint.Zero)
                    LocalFree(outBlob.pbData);
            }
        }

        public static string Unprotect(string? storedValue)
        {
            if (string.IsNullOrEmpty(storedValue))
                return string.Empty;
            if (!storedValue.StartsWith(Prefix, StringComparison.Ordinal))
                return storedValue;

            byte[] encryptedBytes;
            try
            {
                encryptedBytes = Convert.FromBase64String(storedValue.Substring(Prefix.Length));
            }
            catch (FormatException)
            {
                return string.Empty;
            }

            if (encryptedBytes.Length == 0)
                return string.Empty;

            var inBlob = new DataBlob { cbData = encryptedBytes.Length, pbData = Marshal.AllocHGlobal(encryptedBytes.Length) };
            var outBlob = new DataBlob();
            try
            {
                Marshal.Copy(encryptedBytes, 0, inBlob.pbData, encryptedBytes.Length);
                if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, out outBlob))
                {
                    AppError.LogThrottled("SecretProtector.Unprotect",
                        $"DPAPI CryptUnprotectData failed (Win32={Marshal.GetLastWin32Error()}); cleared unreadable secret.");
                    return string.Empty;
                }

                var plainBytes = new byte[outBlob.cbData];
                Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex)
            {
                AppError.LogThrottled("SecretProtector.Unprotect", ex.Message, ex);
                return string.Empty;
            }
            finally
            {
                if (inBlob.pbData != nint.Zero)
                    Marshal.FreeHGlobal(inBlob.pbData);
                if (outBlob.pbData != nint.Zero)
                    LocalFree(outBlob.pbData);
            }
        }
    }

    public sealed class ProtectedSecretConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
                return string.Empty;
            return SecretProtector.Unprotect(reader.GetString());
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        {
            writer.WriteStringValue(SecretProtector.Protect(value));
        }
    }
}
