using System.Text;

namespace Moosek
{
    /// <summary>Impronta a 64 bit (FNV-1a) per i nomi dei file in cache. GetHashCode non va bene: può cambiare a ogni avvio.</summary>
    internal static class StableHash
    {
        public static string Of(string text)
        {
            ulong hash = 14695981039346656037;
            foreach (byte b in Encoding.UTF8.GetBytes(text)) hash = unchecked((hash ^ b) * 1099511628211);
            return hash.ToString("x16");
        }
    }
}
