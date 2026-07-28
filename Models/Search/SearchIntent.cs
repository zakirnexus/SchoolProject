namespace SchoolProject.Models.Search
{
    /// <summary>
    /// The structured pieces recognized inside a free-text search query
    /// (e.g. "engineering colleges bangalore" -> EntityType=College,
    /// CitySlug="bangalore", RemainingQuery="engineering"), plus whatever
    /// text was left over after removing the recognized tokens. The
    /// remaining text still drives the actual relevance ranking; the
    /// recognized pieces become exact filters.
    /// </summary>
    public class SearchIntent
    {
        public string RemainingQuery { get; set; } = string.Empty;

        public SearchEntityType? EntityType { get; set; }

        public string? CityName { get; set; }
        public string? CitySlug { get; set; }

        public string? SyllabusName { get; set; }
        public string? SyllabusSlug { get; set; }

        /// <summary>
        /// True if anything structured was actually recognized. Used to
        /// decide whether a search with an empty RemainingQuery should
        /// still run as a filter-only browse (true) or return nothing (false).
        /// </summary>
        public bool HasStructuredFilters =>
            EntityType.HasValue ||
            !string.IsNullOrWhiteSpace(CitySlug) ||
            !string.IsNullOrWhiteSpace(SyllabusSlug);
    }
}
