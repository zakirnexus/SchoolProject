using SchoolProject.Models.Search;

namespace SchoolProject.Services.Elasticsearch.Interfaces
{
    public interface IQueryIntentParser
    {
        /// <summary>
        /// Extracts recognized entity type / city / syllabus tokens out of
        /// a raw free-text query, returning the structured intent plus
        /// whatever text remains for full-text relevance matching.
        /// </summary>
        Task<SearchIntent> ParseAsync(string rawQuery, CancellationToken cancellationToken = default);
    }
}
