using System;
using System.Runtime.InteropServices;

namespace Moosek.Mac
{
    /// <summary>Quel poco di Objective-C che serve per parlare con macOS.</summary>
    internal static class ObjC
    {
        private const string Runtime = "/usr/lib/libobjc.A.dylib", Foundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        [DllImport(Runtime, EntryPoint = "objc_getClass")] public static extern IntPtr Class(string name);
        [DllImport(Runtime, EntryPoint = "sel_registerName")] public static extern IntPtr Selector(string name);
        [DllImport(Runtime, EntryPoint = "objc_allocateClassPair")] public static extern IntPtr NewClass(IntPtr parent, string name, nint extra);
        [DllImport(Runtime, EntryPoint = "objc_registerClassPair")] public static extern void Register(IntPtr type);
        [DllImport(Runtime, EntryPoint = "class_addMethod")] public static extern byte AddMethod(IntPtr type, IntPtr selector, IntPtr code, string types);
        [DllImport(Runtime, EntryPoint = "objc_autoreleasePoolPush")] private static extern IntPtr Push();
        [DllImport(Runtime, EntryPoint = "objc_autoreleasePoolPop")] private static extern void Pop(IntPtr pool);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern IntPtr Send0(IntPtr to, IntPtr selector);
        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern IntPtr Send1(IntPtr to, IntPtr selector, IntPtr a);
        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern IntPtr Send2(IntPtr to, IntPtr selector, IntPtr a, IntPtr b);
        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern IntPtr SendNumber(IntPtr to, IntPtr selector, double a);
        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern double AskNumber(IntPtr to, IntPtr selector);
        [DllImport(Runtime, EntryPoint = "objc_msgSend")] private static extern byte AskMove(IntPtr to, IntPtr selector, IntPtr url, out IntPtr result, IntPtr error);

        [DllImport(Foundation, CharSet = CharSet.Unicode)] private static extern IntPtr CFStringCreateWithCharacters(IntPtr allocator, string text, nint length);
        [DllImport(Foundation)] public static extern void CFRelease(IntPtr item);
        [DllImport(Foundation)] private static extern nint CFStringGetLength(IntPtr text);
        [DllImport(Foundation)] private static extern unsafe void CFStringGetCharacters(IntPtr text, Range range, char* buffer);
        private struct Range { public nint Start, Length; }

        public static IntPtr Send(IntPtr to, string what) => Send0(to, Selector(what));
        public static IntPtr Send(IntPtr to, string what, IntPtr a) => Send1(to, Selector(what), a);
        public static IntPtr Send(IntPtr to, string what, IntPtr a, IntPtr b) => Send2(to, Selector(what), a, b);
        public static double Number(IntPtr from, string what) => AskNumber(from, Selector(what));
        public static IntPtr Number(double value) => SendNumber(Class("NSNumber"), Selector("numberWithDouble:"), value);
        public static bool Trash(IntPtr manager, IntPtr url, out IntPtr result) => AskMove(manager, Selector("trashItemAtURL:resultingItemURL:error:"), url, out result, IntPtr.Zero) != 0;

        /// <summary>Un testo per macOS. Chi lo chiede lo rilascia.</summary>
        public static IntPtr Text(string text) => CFStringCreateWithCharacters(IntPtr.Zero, text, text.Length);

        public static unsafe string Text(IntPtr text)
        {
            if (text == IntPtr.Zero) return "";
            var all = new char[(int)CFStringGetLength(text)];
            fixed (char* buffer = all) CFStringGetCharacters(text, new Range { Length = all.Length }, buffer);
            return new string(all);
        }

        /// <summary>Gli oggetti temporanei creati qui dentro si liberano alla fine.</summary>
        public static T Pool<T>(Func<T> work)
        {
            IntPtr pool = Push();
            try { return work(); }
            finally { Pop(pool); }
        }

        /// <summary>Chi ha chiesto a macOS di ridurre il movimento non vuole animazioni.</summary>
        public static bool ReduceMotion()
        {
            try { return Pool(() => ((long)Send(Send(Class("NSWorkspace"), "sharedWorkspace"), "accessibilityDisplayShouldReduceMotion") & 0xFF) != 0); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
        }

        public static void HideApp() => Send(Send(Class("NSApplication"), "sharedApplication"), "hide:", IntPtr.Zero);
    }
}
