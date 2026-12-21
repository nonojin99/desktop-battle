using System.Security.Cryptography;
using System.Text;
using DesktopCompanion.Core.Assistant.Secrets;

namespace DesktopCompanion.Modules.Assistant;

/// <summary>
/// Windows DPAPI (CurrentUser scope) with app-specific entropy. Blobs can only be decrypted by the same
/// Windows account on the same PC profile; anything else reads as "no key saved".
/// </summary>
internal sealed class DpapiBytesProtector : IBytesProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DesktopCompanion.Stage4.SecretStore.v1");

    public byte[] Protect(byte[] plaintext) =>
        ProtectedData.Protect(plaintext, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] protectedData) =>
        ProtectedData.Unprotect(protectedData, Entropy, DataProtectionScope.CurrentUser);
}
