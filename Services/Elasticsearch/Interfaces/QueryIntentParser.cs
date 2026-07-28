using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SchoolProject.Data;
using SchoolProject.Models.Search;
using SchoolProject.Services.Elasticsearch.Interfaces;

namespace SchoolProject.Services.Elasticsearch
{
    public class QueryIntentParser : IQueryIntentParser
    {
        private const string CityCacheKey = "intent-parser:cities";
        private const string SyllabusCacheKey = "intent-parser:syllabi";
        private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(30);

        // Linguistic synonyms for entity types. Not DB-driven since these
        // are just English words for "kind of thing", not data.
        private static readonly Dictionary<string, SearchEntityType> EntityTypeTriggers =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["college"] = SearchEntityType.College,
                ["colleges"] = SearchEntityType.College,
                ["institute"] = SearchEntityType.College,
                ["institutes"] = SearchEntityType.College,
                ["school"] = SearchEntityType.School,
                ["schools"] = SearchEntityType.School,
                ["course"] = SearchEntityType.Course,
                ["courses"] = SearchEntityType.Course,
                ["specialization"] = SearchEntityType.Specialization,
                ["specialisation"] = SearchEntityType.Specialization,
                ["specializations"] = SearchEntityType.Specialization,
                ["specialisations"] = SearchEntityType.Specialization,
            };

        // Connector words that carry no search meaning on their own (e.g.
        // "colleges IN bangalore") -- dropped outright rather than left in
        // the leftover query text, where a common word like "in" would
        // otherwise dilute relevance matching against unrelated documents.
        private static readonly HashSet<string> StopWords =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "in", "at", "near", "for", "of", "the", "a", "an", "and", "&"
            };

        // Common alternate spellings for city names, keyed by the alias,
        // valued by the canonical city name we expect to find in the DB.
        private static readonly Dictionary<string, string> CityAliases =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["bangalore"] = "Bengaluru",
                ["bengaluru"] = "Bengaluru",
                ["mysore"] = "Mysuru",
                ["mysuru"] = "Mysuru",
            };

        private readonly AppDbContext _context;
        private readonly IMemoryCache _cache;

        public QueryIntentParser(AppDbContext context, IMemoryCache cache)
        {
            _context = context;
            _cache = cache;
        }

        public async Task<SearchIntent> ParseAsync(
            string rawQuery,
            CancellationToken cancellationToken = default)
        {
            var query = (rawQuery ?? string.Empty).Trim();
            var intent = new SearchIntent { RemainingQuery = query };

            if (query.Length == 0)
                return intent;

            var cities = await GetCityLookupAsync(cancellationToken);
            var syllabi = await GetSyllabusLookupAsync(cancellationToken);

            var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var consumed = new bool[tokens.Length];

            // Try the longest phrases first (multi-word city names like
            // "New Delhi") down to single words, so a one-word pass doesn't
            // chew through part of a multi-word city/course name before the
            // multi-word pass gets a chance to match it whole.
            for (var length = Math.Min(3, tokens.Length); length >= 1; length--)
            {
                for (var start = 0; start + length <= tokens.Length; start++)
                {
                    if (Enumerable.Range(start, length).Any(i => consumed[i]))
                        continue;

                    var phrase = string.Join(" ", tokens.Skip(start).Take(length));

                    if (intent.CitySlug == null &&
                        cities.TryGetValue(NormalizeCityKey(phrase), out var city))
                    {
                        intent.CityName = city.CityName;
                        intent.CitySlug = city.CitySlug;
                        MarkConsumed(consumed, start, length);
                        continue;
                    }

                    if (length != 1)
                        continue;

                    var word = tokens[start];

                    if (StopWords.Contains(word))
                    {
                        consumed[start] = true;
                        continue;
                    }

                    if (intent.SyllabusSlug == null &&
                        syllabi.TryGetValue(word, out var syllabus))
                    {
                        intent.SyllabusName = syllabus.SyllabusName;
                        intent.SyllabusSlug = syllabus.SyllabusSlug;
                        consumed[start] = true;
                        continue;
                    }

                    if (intent.EntityType == null &&
                        EntityTypeTriggers.TryGetValue(word, out var entityType))
                    {
                        intent.EntityType = entityType;
                        consumed[start] = true;
                    }
                }
            }

            intent.RemainingQuery = string.Join(
                " ",
                tokens.Where((_, i) => !consumed[i]));

            return intent;
        }

        private static void MarkConsumed(bool[] consumed, int start, int length)
        {
            for (var i = start; i < start + length; i++)
                consumed[i] = true;
        }

        private static string NormalizeCityKey(string phrase)
        {
            var lower = phrase.ToLowerInvariant();
            return CityAliases.TryGetValue(lower, out var canonical)
                ? canonical.ToLowerInvariant()
                : lower;
        }

        private async Task<Dictionary<string, (string CityName, string CitySlug)>> GetCityLookupAsync(
            CancellationToken cancellationToken)
        {
            if (_cache.TryGetValue(CityCacheKey, out Dictionary<string, (string CityName, string CitySlug)>? cached) &&
                cached != null)
            {
                return cached;
            }

            var rows = await _context.Cities
                .Where(c => c.CityName != null && c.CitySlug != null)
                .Select(c => new { c.CityName, c.CitySlug })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var lookup = new Dictionary<string, (string CityName, string CitySlug)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                lookup[row.CityName!.ToLowerInvariant()] = (row.CityName!, row.CitySlug!);
            }

            // Fold in known aliases so e.g. "bangalore" resolves to
            // whatever slug the canonical "Bengaluru" row actually has.
            foreach (var (alias, canonical) in CityAliases)
            {
                if (lookup.TryGetValue(canonical.ToLowerInvariant(), out var target))
                    lookup[alias.ToLowerInvariant()] = target;
            }

            _cache.Set(CityCacheKey, lookup, CacheDuration);
            return lookup;
        }

        private async Task<Dictionary<string, (string SyllabusName, string SyllabusSlug)>> GetSyllabusLookupAsync(
            CancellationToken cancellationToken)
        {
            if (_cache.TryGetValue(SyllabusCacheKey, out Dictionary<string, (string SyllabusName, string SyllabusSlug)>? cached) &&
                cached != null)
            {
                return cached;
            }

            var rows = await _context.Syllabuses
                .Where(s => s.SyllabusName != null && s.SyllabusSlug != null)
                .Select(s => new { s.SyllabusName, s.SyllabusSlug })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var lookup = new Dictionary<string, (string SyllabusName, string SyllabusSlug)>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows)
            {
                lookup[row.SyllabusName!.ToLowerInvariant()] = (row.SyllabusName!, row.SyllabusSlug!);
            }

            _cache.Set(SyllabusCacheKey, lookup, CacheDuration);
            return lookup;
        }
    }
}