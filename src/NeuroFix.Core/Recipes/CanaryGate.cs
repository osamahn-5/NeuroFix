using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NeuroFix.Core.Recipes;

/// <summary>
/// بوابة Canary حتمية: الدلو = أول 4 بايتات (big-endian) من SHA-256 لـ UTF-8 <c>installId + ":" + recipeId</c>،
/// باقي القسمة على 100. الجهاز مشمول إن كان الدلو &lt; النسبة. نفس الجهاز يبقى في نفس الدلو للوصفة نفسها دائماً.
/// </summary>
public static class CanaryGate
{
    public static bool IsIncluded(string installId, string recipeId, int percent)
    {
        if (string.IsNullOrWhiteSpace(installId) || string.IsNullOrWhiteSpace(recipeId) || percent <= 0)
        {
            return false;
        }

        return Bucket(installId, recipeId) < percent;
    }

    /// <summary>الدلو 0..99 (للاختبار والتشخيص).</summary>
    internal static int Bucket(string installId, string recipeId)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(installId + ":" + recipeId), hash);
        return (int)(BinaryPrimitives.ReadUInt32BigEndian(hash) % 100);
    }
}
