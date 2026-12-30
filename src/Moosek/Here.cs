namespace Moosek
{
    /// <summary>Ciò che cambia da un sistema all'altro. Il nucleo è lo stesso su Windows e su Mac.</summary>
    internal static class Here
    {
#if MAC
        public const char Slash = '/';
        public const string SlashText = "/";
        /// <summary>Il nome del sistema, per gli avvisi.</summary>
        public const string System = "macOS";
#else
        public const char Slash = '\\';
        public const string SlashText = "\\";
        /// <summary>Il nome del sistema, per gli avvisi.</summary>
        public const string System = "Windows";
#endif
    }
}
