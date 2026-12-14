// DeltaChat for Windows 10 Mobile - a Delta Chat client built on the Miranda NG DeltaChat protocol.
// Copyright (C) 2026
//
// This program is free software; you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation; either version 2 of the License, or (at your option) any later
// version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT
// ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS
// FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program; see the LICENSE file. If not, see <https://www.gnu.org/licenses/>.

// The interface language: looking strings up, and choosing which language they come in.
// Text in XAML is bound by x:Uid; this covers the rest - messages built at runtime, menu
// items, dialog buttons.
using System;
using Windows.ApplicationModel.Resources;
using Windows.Globalization;
using Windows.UI.Xaml;

namespace DeltaChat.W10M.Platform
{
    public static class Strings
    {
        static readonly ResourceLoader Loader = ResourceLoader.GetForViewIndependentUse();

        /// <summary>The string for a key, or the key itself when there is none.</summary>
        public static string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            try
            {
                var text = Loader.GetString(key);
                return string.IsNullOrEmpty(text) ? key : text;
            }
            catch (Exception) { return key; }
        }

        public static string Format(string key, params object[] args)
        {
            var text = Get(key);
            try { return string.Format(text, args); }
            catch (FormatException) { return text; }
        }

        public sealed class Language
        {
            public readonly string Tag;
            public readonly string Name;
            public Language(string tag, string name) { Tag = tag; Name = name; }
            public override string ToString() { return Name; }
        }

        /// <summary>Each named in itself, never translated.</summary>
        public static readonly Language[] Supported =
        {
            new Language("en-US", "English"),
            new Language("ru", "Русский"),
            new Language("uk", "Українська"),
            new Language("he", "עברית"),
        };

        public const string Default = "en-US";

        public static string Current
        {
            get
            {
                var chosen = ApplicationLanguages.PrimaryLanguageOverride;
                return string.IsNullOrEmpty(chosen) ? Default : chosen;
            }
        }

        public static void Apply(string tag)
        {
            if (string.IsNullOrEmpty(tag)) tag = Default;
            try { ApplicationLanguages.PrimaryLanguageOverride = tag; }
            catch (Exception) { }
        }

        /// <summary>English unless something else was chosen; the phone's own language is not followed.</summary>
        public static void EnsureChosen()
        {
            if (string.IsNullOrEmpty(ApplicationLanguages.PrimaryLanguageOverride)) Apply(Default);
        }

        public static FlowDirection DirectionFor(string tag)
        {
            return (tag ?? "").StartsWith("he", StringComparison.OrdinalIgnoreCase) || (tag ?? "").StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }
}
