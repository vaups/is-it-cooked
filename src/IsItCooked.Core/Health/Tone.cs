// SPDX-License-Identifier: GPL-3.0-or-later
namespace IsItCooked
{
    /// <summary>How a value should look. The window turns each tone into a colour that suits the light or dark theme.</summary>
    public enum Tone { Normal, Muted, Good, Info, Warn, Bad, Accent }

    /// <summary>Finding levels (0 OK, 1 info, 2 warning, 3 problem) in words and tones.</summary>
    public static class Levels
    {
        /// <summary>Level -1 means "not known yet".</summary>
        public const int Unknown = -1;

        public static Tone ToTone(int level)
        {
            return level >= 3 ? Tone.Bad : level == 2 ? Tone.Warn : level == 1 ? Tone.Info : level == 0 ? Tone.Good : Tone.Muted;
        }

        /// <summary>The Overview's verdict.</summary>
        public static string Verdict(int level)
        {
            return level >= 3 ? "Cooked" : level == 2 ? "Getting toasty" : level >= 0 ? "Not cooked" : "Checking...";
        }

        /// <summary>A status in one word, for screen readers and anywhere colour alone would carry it.</summary>
        public static string Word(int level)
        {
            return level >= 3 ? "Problem" : level == 2 ? "Warning" : level == 1 ? "Note" : level == 0 ? "OK" : "Checking";
        }
    }
}
