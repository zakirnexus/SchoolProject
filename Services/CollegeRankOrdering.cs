using System.Text.RegularExpressions;
using SchoolProject.Models.Colleges;

namespace SchoolProject.Services
{
    public static class CollegeRankOrdering
    {
        // Which NIRF category applies to a listing page; null if none matches
        public static string? NirfCategoryFor(string? listing)
        {
            var text = (listing ?? "").ToLowerInvariant();
            bool Has(string pattern) => Regex.IsMatch(text, pattern);

            if (Has(@"polytechnic|diploma")) return null;
            if (Has(@"architect")) return "Architecture and Planning";
            if (Has(@"engineering|\bb\.?e\b|\bb[\s.\-]?tech\b")) return "Engineering";
            if (Has(@"pharm")) return "Pharmacy";
            if (Has(@"\bmbbs\b|\bmedical\b")) return "Medical";
            if (Has(@"\blaw\b|\bllb\b")) return "Law";
            if (Has(@"\bmba\b|\bmanagement\b") && !Has("hotel")) return "Management";
            return null;
        }

        // Sponsored first, then institutes offering all group courses, then NIRF rank, then your existing listing order
        public static IQueryable<College> OrderByNirf(
            this IQueryable<College> query,
            IQueryable<InstituteRanking> rankings,
            string? category,
            out int? year,
            int[]? priorityInstituteIds = null)
        {
            var nirf = rankings.Where(r =>
                r.Category!.Agency!.Name == "NIRF" &&
                r.Category.Name == category &&
                r.Scope == "National");

            int? latest = category == null ? null : nirf.Max(r => (int?)r.RankYear);
            year = latest;

            return query
                .OrderBy(c => c.IsSponsored && c.ListingRank > 0 ? 0 : 1)
                .ThenBy(c => c.IsSponsored && c.ListingRank > 0 ? c.ListingRank : 0)
                // Institutes offering every course in a combined listing group (e.g. B.Des + M.Des)
                .ThenBy(c => priorityInstituteIds != null && priorityInstituteIds.Contains(c.InstituteId) ? 0 : 1)
                .ThenBy(c => nirf
                    .Where(r => r.InstituteId == c.InstituteId && r.RankYear == latest)
                    .Select(r => (int?)r.RankFrom)
                    .FirstOrDefault() ?? int.MaxValue)
                .ThenBy(c => c.ListingRank == null || c.ListingRank == 0 ? 1 : 0)
                .ThenBy(c => c.ListingRank)
                .ThenBy(c => c.InstituteName);
        }
    }
}
