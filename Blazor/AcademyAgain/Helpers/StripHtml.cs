using System;
using System.Text.RegularExpressions;

namespace AcademyAgain.Helpers
{
    public static class StripHtml
    {
        private static readonly Regex Tags = new Regex("<[^>]+>", RegexOptions.Compiled);
        public static string? From(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return html;
            var text = Tags.Replace(html, " ");
            text = text.Replace("\n", " ").Replace("\r", " ");
            text = Regex.Replace(text, "\\s+", " ");
            return text.Trim();
        }
    }
}
