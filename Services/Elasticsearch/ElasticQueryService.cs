using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.QueryDsl;
using Microsoft.Extensions.Logging;
using SchoolProject.Models.Search;
using SchoolProject.Services.Elasticsearch.Interfaces;

namespace SchoolProject.Services.Elasticsearch
{
    public class ElasticQueryService : IElasticQueryService
    {
        private const string IndexName = "be_search_v1";

        // General-purpose fields for the broad "catch everything else"
        // clause. Deliberately does NOT include fuzziness -- fuzzy matching
        // is scoped only to the title (see BuildRelevanceQuery), so a weak
        // fuzzy hit buried in a course/specialization list can't outrank an
        // exact or near-exact match on the entity's actual name.
        private static readonly string[] BroadSearchFields =
        {
            "searchText^2",
            "keywords^2",
            "courseNames^2",
            "specializationNames^2",
            "cityName",
            "localityName",
            "description"
        };

        private readonly ElasticsearchClient _client;
        private readonly ILogger<ElasticQueryService> _logger;

        public ElasticQueryService(
            ElasticsearchClient client,
            ILogger<ElasticQueryService> logger)
        {
            _client = client;
            _logger = logger;
        }

        public async Task<SearchQueryResult> SearchAsync(
            ElasticSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            var queryText = (request.Query ?? string.Empty).Trim();

            var page = request.Page <= 0 ? 1 : request.Page;
            var pageSize = request.Size <= 0 ? 20 : Math.Min(request.Size, 100);
            var from = (page - 1) * pageSize;

            // Always-on filters plus whatever optional facet filters were
            // supplied on the request. NOTE: citySlug/localitySlug/
            // syllabusSlugs/nsewcName are natively "keyword" type under the
            // explicit mapping (see ElasticBulkIndexer.CreateIndexAsync) --
            // no ".keyword" suffix needed or valid anymore.
            var filters = new List<Action<QueryDescriptor<ElasticSearchDocument>>>
            {
                f => f.Term(t => t.Field("isActive").Value(true))
            };

            if (!string.IsNullOrWhiteSpace(request.DocType) &&
                Enum.TryParse<SearchEntityType>(request.DocType, ignoreCase: true, out var entityType))
            {
                filters.Add(f => f.Term(t => t.Field("entityType").Value(entityType.ToString())));
            }

            if (!string.IsNullOrWhiteSpace(request.CitySlug))
                filters.Add(f => f.Term(t => t.Field("citySlug").Value(request.CitySlug)));

            if (!string.IsNullOrWhiteSpace(request.LocalitySlug))
                filters.Add(f => f.Term(t => t.Field("localitySlug").Value(request.LocalitySlug)));

            if (!string.IsNullOrWhiteSpace(request.SyllabusSlug))
                filters.Add(f => f.Term(t => t.Field("syllabusSlugs").Value(request.SyllabusSlug)));

            if (!string.IsNullOrWhiteSpace(request.NsewcName))
                filters.Add(f => f.Term(t => t.Field("nsewcName").Value(request.NsewcName)));

            // With no free text AND no filters, there's nothing to search
            // for. But with no free text and at least one filter (e.g. the
            // intent parser recognized "colleges in bangalore" as entirely
            // structured, leaving no leftover text), that's a valid
            // filter-only browse -- run it as match_all + filters instead
            // of bailing out with zero results.
            var hasFilters = filters.Count > 1;

            if (string.IsNullOrWhiteSpace(queryText) && !hasFilters)
                return new SearchQueryResult();

            try
            {
                var response = await _client.SearchAsync<ElasticSearchDocument>(s => s
                    .Index(IndexName)
                    .From(from)
                    .Size(pageSize)
                    .Query(q => q.Bool(b =>
                    {
                        b.Filter(filters.ToArray());

                        if (string.IsNullOrWhiteSpace(queryText))
                            b.Must(m => m.MatchAll());
                        else
                            BuildRelevanceShoulds(b, queryText);
                    }))
                    .Sort(
                        so => so.Score(sc => sc.Order(SortOrder.Desc)),
                        so => so.Field(fs => fs.Field("boostScore").Order(SortOrder.Desc)))
                    .Aggregations(a => a
                        .Add("by_type", agg => agg
                            .Terms(t => t.Field("entityType").Size(10)))),
                    cancellationToken);

                if (!response.IsValidResponse)
                {
                    _logger.LogWarning(
                        "Elasticsearch search returned an invalid response for query '{Query}'. Error: {Error}. Debug: {Debug}",
                        queryText,
                        response.ElasticsearchServerError?.ToString(),
                        response.DebugInformation);

                    return new SearchQueryResult();
                }

                var results = response.Documents
                    .Select(MapToViewModel)
                    .ToList();

                var facetCounts = new Dictionary<string, long>();
                var byType = response.Aggregations?.GetStringTerms("by_type");

                if (byType != null)
                {
                    foreach (var bucket in byType.Buckets)
                    {
                        var key = bucket.Key.ToString();
                        if (!string.IsNullOrWhiteSpace(key))
                            facetCounts[key] = bucket.DocCount;
                    }
                }
                else
                {
                    _logger.LogDebug(
                        "by_type aggregation did not return string terms buckets; facet counts unavailable for query '{Query}'.",
                        queryText);
                }

                return new SearchQueryResult
                {
                    Results = results,
                    Total = response.Total,
                    FacetCounts = facetCounts
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Elasticsearch search threw for query '{Query}'.", queryText);
                return new SearchQueryResult();
            }
        }

        public async Task<List<AutoCompleteResult>> AutoCompleteAsync(
            string term,
            int size = 10,
            CancellationToken cancellationToken = default)
        {
            term = (term ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(term))
                return new List<AutoCompleteResult>();

            size = size <= 0 ? 10 : Math.Min(size, 20);

            const string suggesterName = "title-suggest";

            try
            {
                var response = await _client.SearchAsync<ElasticSearchDocument>(s => s
                    .Index(IndexName)
                    .Suggest(su => su
                        .AddSuggester(suggesterName, sg => sg
                            .Prefix(term)
                            .Completion(c => c
                                .Field("suggest")
                                .Size(size)
                                .SkipDuplicates()
                                .Fuzzy(f => f.Fuzziness(new Fuzziness("AUTO")))))),
                    cancellationToken);

                if (!response.IsValidResponse)
                {
                    _logger.LogWarning(
                        "Elasticsearch completion suggester returned an invalid response for term '{Term}'. Error: {Error}",
                        term,
                        response.ElasticsearchServerError?.ToString());

                    return new List<AutoCompleteResult>();
                }

                var results = new List<AutoCompleteResult>();
                var suggestEntries = response.Suggest?.GetCompletion(suggesterName);

                if (suggestEntries != null)
                {
                    foreach (var entry in suggestEntries)
                    {
                        foreach (var option in entry.Options)
                        {
                            var doc = option.Source;

                            if (doc == null || string.IsNullOrWhiteSpace(doc.Title))
                                continue;

                            results.Add(new AutoCompleteResult
                            {
                                Label = $"{doc.Title} ({doc.EntityType})",
                                Value = doc.Title ?? string.Empty,
                                Url = doc.Url ?? string.Empty,
                                Type = doc.EntityType.ToString()
                            });
                        }
                    }
                }

                return results
                    .GroupBy(r => r.Value)
                    .Select(g => g.First())
                    .Take(size)
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Elasticsearch autocomplete threw for term '{Term}'.", term);
                return new List<AutoCompleteResult>();
            }
        }


        /// <summary>
        /// Builds the tiered "should" relevance clauses for the main search
        /// query. Each tier scores independently and Elasticsearch sums the
        /// scores of whichever tiers match, so a document that is BOTH an
        /// exact title match AND mentions the term elsewhere scores even
        /// higher -- but a document that only weakly matches via the broad
        /// tier can't out-rank one with a real title match, because the
        /// broad tier alone scores far lower than the title tiers.
        ///
        /// Tier 1 (boost 15): exact phrase anywhere in the title.
        ///   "BMS College of Engineering" for query "bms" -> strong hit.
        /// Tier 2 (boost 10): the title starts with the query text.
        /// Tier 3 (boost 5):  fuzzy match on the title only (typo tolerance
        ///   stays scoped to the entity's actual name, not to every field).
        /// Tier 4 (no boost): the previous broad multi_match across
        ///   searchText/keywords/courseNames/specializationNames/city/
        ///   locality/description -- catches everything else, but without
        ///   fuzziness, so it can't manufacture false-positive matches the
        ///   way the old single fuzzy multi_match could.
        /// </summary>
        private static void BuildRelevanceShoulds(
            BoolQueryDescriptor<ElasticSearchDocument> b,
            string queryText)
        {
            b.Should(
                sh => sh.MatchPhrase(mp => mp
                    .Field("title")
                    .Query(queryText)
                    .Boost(15)),
                sh => sh.MatchPhrasePrefix(mp => mp
                    .Field("title")
                    .Query(queryText)
                    .Boost(10)),
                // Fuzziness deliberately uses the plain "standard" analyzer
                // instead of the field's synonym_search_analyzer here. The
                // synonym graph expands short abbreviations like "mba" into
                // several tiny standalone tokens (e.g. "a", "of", "b") --
                // fine for exact/phrase matching, but combined with fuzzy
                // matching those ultra-common short tokens fuzzy-match an
                // enormous number of unrelated documents. Keeping this tier
                // on the plain analyzer keeps typo tolerance scoped to
                // genuine misspellings of the literal query text; synonym
                // equivalence is still handled correctly by the phrase
                // tiers above and the broad multi_match tier below.
                sh => sh.Match(mt => mt
                    .Field("title")
                    .Query(queryText)
                    .Analyzer("standard")
                    .Fuzziness(new Fuzziness("AUTO"))
                    .Boost(5)),
                sh => sh.MultiMatch(mm => mm
                    .Query(queryText)
                    .Fields(BroadSearchFields)
                    .Type(TextQueryType.BestFields))
            );

            b.MinimumShouldMatch(1);
        }

        private static SearchResultViewModel MapToViewModel(ElasticSearchDocument d)
        {
            return new SearchResultViewModel
            {
                InstituteId = d.EntityId,
                Title = d.Title ?? string.Empty,
                Url = d.Url ?? string.Empty,
                Type = d.EntityType.ToString(),

                Logo = d.Logo,
                CampusImage = d.CampusImage,
                Address = d.Address,
                Ownership = d.OwnershipName,
                EstablishedYear = d.EstablishedYear,
                Accreditation = d.Accreditation,
                Website = d.Website,
                Phone = d.Phone,

                MatchingCourses = d.CourseNames ?? new List<string>(),
                MatchReason = "Elasticsearch",

                Description = d.Description ?? d.MetaDescription ?? string.Empty,

                Sponsored = d.IsSponsored,
                Featured = d.IsFeatured,
                ListingRank = d.ListingRank ?? 0,

                PlacementPercentage = d.PlacementPercentage,
                HostelAvailable = d.HostelAvailable,
                WifiCampus = d.WifiCampus,
                ScholarshipAvailable = d.ScholarshipAvailable,

                Score = (int)Math.Round(d.BoostScore)
            };
        }
    }
}
