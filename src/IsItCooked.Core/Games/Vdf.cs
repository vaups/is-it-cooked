// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IsItCooked
{
    /// <summary>
    /// Reads Valve's KeyValues text files (libraryfolders.vdf, appmanifest_*.acf): a quoted key, then a quoted value or a
    /// { block }. Keys match without regard to case, as in Steam. Read only: the app never writes Steam's files.
    /// </summary>
    public sealed class Vdf
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Vdf> blocks = new Dictionary<string, Vdf>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> order = new List<string>();

        /// <summary>A value in this block, or null.</summary>
        public string this[string key] { get { string v; return key != null && values.TryGetValue(key, out v) ? v : null; } }

        /// <summary>A block inside this one, or null.</summary>
        public Vdf Block(string key) { Vdf b; return key != null && blocks.TryGetValue(key, out b) ? b : null; }

        /// <summary>The blocks inside this one, in file order.</summary>
        public IEnumerable<KeyValuePair<string, Vdf>> Blocks { get { foreach (var k in order) yield return new KeyValuePair<string, Vdf>(k, blocks[k]); } }

        /// <summary>The values in this block (not the blocks).</summary>
        public IEnumerable<KeyValuePair<string, string>> Values { get { return values; } }

        public static Vdf Parse(string text)
        {
            var root = new Vdf();
            int i = 0;
            root.Read(text ?? "", ref i);
            return root;
        }

        /// <summary>The file, or null if it can't be read.</summary>
        public static Vdf Load(string path)
        {
            try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
            catch { return null; }
        }

        void Read(string s, ref int i)
        {
            string key, val;
            bool quoted, valQuoted;
            while (Next(s, ref i, out key, out quoted))
            {
                if (!quoted && key == "}") return;
                if (!quoted && key == "{") { new Vdf().Read(s, ref i); continue; }   // a block with no name: skipped
                if (!Next(s, ref i, out val, out valQuoted)) return;
                if (!valQuoted && val == "{")
                {
                    var b = new Vdf();
                    b.Read(s, ref i);
                    if (!blocks.ContainsKey(key)) order.Add(key);
                    blocks[key] = b;
                }
                else if (!valQuoted && val == "}") return;   // a name with no value at the end of a block
                else values[key] = val;
            }
        }

        /// <summary>The next quoted or bare word, or a brace. Skips spaces, // comments and conditions such as [$WIN32].</summary>
        static bool Next(string s, ref int i, out string text, out bool quoted)
        {
            text = null; quoted = false;
            while (i < s.Length)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
                if (c == '[') { while (i < s.Length && s[i] != ']') i++; i++; continue; }
                break;
            }
            if (i >= s.Length) return false;
            char ch = s[i];
            if (ch == '{' || ch == '}') { text = ch.ToString(); i++; return true; }
            var sb = new StringBuilder();
            if (ch == '"')
            {
                quoted = true;
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        char e = s[i + 1];
                        sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e);
                        i += 2;
                        continue;
                    }
                    sb.Append(s[i++]);
                }
                i++;
            }
            else
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] != '{' && s[i] != '}' && s[i] != '"') sb.Append(s[i++]);
            text = sb.ToString();
            return true;
        }
    }
}
