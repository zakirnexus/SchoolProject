using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SchoolProject.Services
{
    /// <summary>
    /// Builds and parses tuition listing URLs of the form /{course}-tutions-in-{city}.
    /// Some course slugs in the database already end with "-tutions" (e.g. "cbse-tutions"),
    /// so the suffix must never be added twice.
    /// </summary>
    public static class TuitionUrl
    {
        public const string Suffix = "-tutions";

        /// <summary>
        /// Boards whose "{board}-tutions" page also lists institutes attached to that
        /// board's coaching courses. Add a board here to enable it; no other code changes.
        /// </summary>
        private static readonly HashSet<string> Boards = new(StringComparer.OrdinalIgnoreCase)
        {
            "cbse", "icse", "isc", "sslc", "igcse", "ib"
        };

        /// <summary>"cbse-tutions" or "cbse" -> "cbse"</summary>
        public static string BaseSlug(string courseSlug)
        {
            if (string.IsNullOrWhiteSpace(courseSlug))
                return courseSlug;

            return courseSlug.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)
                ? courseSlug[..^Suffix.Length]
                : courseSlug;
        }

        /// <summary>("cbse-tutions", "bangalore") -> "/cbse-tutions-in-bangalore"</summary>
        public static string Build(string courseSlug, string citySlug)
            => $"/{BaseSlug(courseSlug)}{Suffix}-in-{citySlug}";

        /// <summary>
        /// "cbse-tutions" -> "cbse". Returns null for anything that is not exactly
        /// "{known board}-tutions" (e.g. "cbse-senior-secondary-school-tutions", "maths-tutions"),
        /// so only whole-board pages are expanded.
        /// </summary>
        public static string? BoardKey(string? courseSlug)
        {
            if (string.IsNullOrWhiteSpace(courseSlug) ||
                !courseSlug.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
                return null;

            var baseSlug = BaseSlug(courseSlug).ToLowerInvariant();
            return Boards.Contains(baseSlug) ? baseSlug : null;
        }

        /// <summary>
        /// True when the slug contains the board as a whole hyphen-separated token:
        /// ("std-ix-x-cbse", "cbse") -> true; ("std-xi-xii-isc-coaching", "icse") -> false.
        /// </summary>
        public static bool HasBoardToken(string slug, string board)
            => slug.Split('-', StringSplitOptions.RemoveEmptyEntries)
                   .Contains(board, StringComparer.OrdinalIgnoreCase);

        /// <summary>True when the slug contains any known board as a whole token.</summary>
        public static bool HasAnyBoardToken(string slug)
            => Boards.Any(b => HasBoardToken(slug, b));

        /// <summary>
        /// "CBSE Tutions" -> "CBSE". Used for page titles/descriptions that append
        /// "Tutions" themselves.
        /// </summary>
        public static string StripTuitionWord(string displayName)
            => string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : Regex.Replace(displayName, @"\s+tu(i)?tions?\s*$", "", RegexOptions.IgnoreCase).Trim();
    }

    /// <summary>
    /// Helpers for coaching course slugs and names. Slugs such as "std-xi-xii-isc-coaching"
    /// end with "-coaching"; those courses are listed on the tuition URL instead.
    /// </summary>
    public static class CoachingUrl
    {
        public const string Suffix = "-coaching";

        /// <summary>"std-xi-xii-isc-coaching" or "std-xi-xii-isc" -> "std-xi-xii-isc"</summary>
        public static string BaseSlug(string courseSlug)
        {
            if (string.IsNullOrWhiteSpace(courseSlug))
                return courseSlug;

            return courseSlug.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)
                ? courseSlug[..^Suffix.Length]
                : courseSlug;
        }

        /// <summary>"Std XI &amp; XII ISC Coaching" -> "Std XI &amp; XII ISC"</summary>
        public static string StripCoachingWord(string displayName)
            => string.IsNullOrWhiteSpace(displayName)
                ? displayName
                : Regex.Replace(displayName, @"\s+coaching\s*$", "", RegexOptions.IgnoreCase).Trim();
    }
}
