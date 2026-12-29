using System.Runtime.InteropServices;
using System.Windows;

namespace Lab_Feedback_WPF.Services
{
    /// <summary>Copies text to the clipboard, which another program can hold for a moment.</summary>
    public static class ClipboardText
    {
        public const string BusyMessage = "The clipboard is busy, so nothing was copied. Try again.";

        // WPF waits about a second within each attempt, and the window is frozen meanwhile.
        private const int Attempts = 3;

        /// <summary>False when the clipboard stayed busy.</summary>
        /// <param name="copy">Replaces the real clipboard in tests.</param>
        public static bool TryCopy(string text, Action<string>? copy = null)
        {
            copy ??= t => Clipboard.SetDataObject(t, true);
            for (var attempt = 0; attempt < Attempts; attempt++)
            {
                try
                {
                    copy(text);
                    return true;
                }
                catch (ExternalException)
                {
                }
            }
            return false;
        }
    }
}
