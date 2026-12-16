using Elastic.Clients.Elasticsearch;
using Microsoft.Extensions.Logging;
using SchoolProject.Models.Search;
using SchoolProject.Services.Elasticsearch.Interfaces;
using SchoolProject.Services.Search;

namespace SchoolProject.Services.Elasticsearch
{
    public class ElasticBulkIndexer : IElasticBulkIndexer
    {
        private const string IndexName = "be_search_v1";

        // Number of documents sent per _bulk request. Keeps individual HTTP
        // payloads reasonable as the index grows (schools + colleges +
        // courses + specializations can add up to several thousand docs).
        private const int BatchSize = 500;

        private readonly ElasticsearchClient _client;
        private readonly SearchIndexBuilder _builder;
        private readonly ILogger<ElasticBulkIndexer> _logger;

        public ElasticBulkIndexer(
            ElasticsearchClient client,
            SearchIndexBuilder builder,
            ILogger<ElasticBulkIndexer> logger)
        {
            _client = client;
            _builder = builder;
            _logger = logger;
        }

        public async Task RebuildIndexAsync(
            CancellationToken cancellationToken = default)
        {
            await DeleteIndexAsync(cancellationToken);
            await CreateIndexAsync(cancellationToken);

            // Build every entity type's documents in a single pass rather
            // than fetching per-type, avoiding repeated EF round-trips.
            var docs = await _builder.BuildDocumentsAsync(cancellationToken);
            await IndexDocumentsAsync(docs, cancellationToken);
        }

        public async Task DeleteIndexAsync(
            CancellationToken cancellationToken = default)
        {
            var exists = await _client.Indices.ExistsAsync(
                IndexName,
                cancellationToken);

            if (exists.Exists)
            {
                await _client.Indices.DeleteAsync(
                    IndexName,
                    cancellationToken);
            }
        }

        private const string SynonymAnalyzerName = "synonym_search_analyzer";
        private const string SynonymFilterName = "course_synonyms";

        /// <summary>
        /// Creates the index with an explicit mapping. Title gets
        /// search_as_you_type for prefix/infix autocomplete-style matching;
        /// Suggest gets a completion suggester for File 3. Slugs/IDs/flags
        /// are mapped as keyword/integer/boolean so they can be filtered on
        /// exactly; display/free-text fields are mapped as text so they
        /// participate in full-text relevance scoring.
        ///
        /// The synonym_search_analyzer (File 5) is applied as a SEARCH-time
        /// analyzer only, not an index-time one -- documents are indexed
        /// with the plain default analyzer, and synonym expansion happens
        /// only when a query is analyzed. This is the standard recommended
        /// approach: it avoids index bloat/duplication from expanding every
        /// document at index time, and means the synonym list (see
        /// SearchSynonyms.cs) can be edited and picked up on the next
        /// search without needing a full reindex.
        /// </summary>
        public async Task CreateIndexAsync(
            CancellationToken cancellationToken = default)
        {
            await _client.Indices.CreateAsync<ElasticSearchDocument>(c => c
                .Index(IndexName)
                .Settings(se => se
                    .Analysis(an => an
                        .TokenFilters(tf => tf
                            .SynonymGraph(SynonymFilterName, sg => sg
                                .Synonyms(SearchSynonyms.EquivalenceGroups)))
                        .Analyzers(az => az
                            .Custom(SynonymAnalyzerName, ca => ca
                                .Tokenizer("standard")
                                .Filter("lowercase", SynonymFilterName)))))
                .Mappings(m => m
                    .Properties(p => p
                        .Keyword(f => f.Id!)
                        .Keyword(f => f.EntityType!)
                        .IntegerNumber(f => f.EntityId!)
                        .SearchAsYouType(f => f.Title!, sa => sa
                            .SearchAnalyzer(SynonymAnalyzerName))
                        .Keyword(f => f.Slug!)
                        .Keyword(f => f.Url!)

                        .IntegerNumber(f => f.CityId!)
                        .Text(f => f.CityName!)
                        .Keyword(f => f.CitySlug!)

                        .IntegerNumber(f => f.LocalityId!)
                        .Text(f => f.LocalityName!)
                        .Keyword(f => f.LocalitySlug!)

                        .IntegerNumber(f => f.NsewcId!)
                        .Keyword(f => f.NsewcName!)

                        .IntegerNumber(f => f.SyllabusIds!)
                        .Text(f => f.SyllabusNames!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))
                        .Keyword(f => f.SyllabusSlugs!)

                        .IntegerNumber(f => f.CoedId!)
                        .Text(f => f.CoedName!)

                        .IntegerNumber(f => f.OwnershipId!)
                        .Text(f => f.OwnershipName!)

                        .IntegerNumber(f => f.StateId!)
                        .Text(f => f.StateName!)

                        .IntegerNumber(f => f.CourseIds!)
                        .Text(f => f.CourseNames!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))
                        .Text(f => f.SpecializationNames!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))

                        .Text(f => f.Address!)
                        .Keyword(f => f.Pincode!)
                        .Text(f => f.Keywords!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))
                        .Text(f => f.MetaDescription!)
                        .Text(f => f.Description!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))

                        .IntegerNumber(f => f.ListingRank!)
                        .Boolean(f => f.IsSponsored!)
                        .Boolean(f => f.IsFeatured!)
                        .Boolean(f => f.IsActive!)

                        .Keyword(f => f.Logo!)
                        .Keyword(f => f.CampusImage!)
                        .Text(f => f.Accreditation!)
                        .IntegerNumber(f => f.EstablishedYear!)
                        .Keyword(f => f.Website!)
                        .Keyword(f => f.Phone!)

                        .IntegerNumber(f => f.PlacementPercentage!)
                        .Boolean(f => f.HostelAvailable!)
                        .Boolean(f => f.WifiCampus!)
                        .Boolean(f => f.ScholarshipAvailable!)

                        .Text(f => f.SearchText!, ta => ta
                            .SearchAnalyzer(SynonymAnalyzerName))
                        .DoubleNumber(f => f.BoostScore!)
                        .Date(f => f.IndexedOn!)
                        .Keyword(f => f.Source!)
                        .Completion(f => f.Suggest!)
                    )
                ),
                cancellationToken);
        }

        public async Task IndexSchoolsAsync(
            CancellationToken cancellationToken = default)
        {
            await BulkIndexEntityTypeAsync(
                SearchEntityType.School,
                cancellationToken);
        }

        public async Task IndexCollegesAsync(
            CancellationToken cancellationToken = default)
        {
            await BulkIndexEntityTypeAsync(
                SearchEntityType.College,
                cancellationToken);
        }

        public async Task IndexCoursesAsync(
            CancellationToken cancellationToken = default)
        {
            await BulkIndexEntityTypeAsync(
                SearchEntityType.Course,
                cancellationToken);
        }

        public async Task IndexSpecializationsAsync(
            CancellationToken cancellationToken = default)
        {
            await BulkIndexEntityTypeAsync(
                SearchEntityType.Specialization,
                cancellationToken);
        }

        /// <summary>
        /// Indexes just one entity type on its own (e.g. for a partial,
        /// targeted reindex). Still calls BuildDocumentsAsync, which builds
        /// documents for ALL entity types before filtering down to the one
        /// requested here -- fine for an occasional, targeted reindex, but
        /// RebuildIndexAsync avoids calling this repeatedly for a full
        /// rebuild (see RebuildIndexAsync above).
        /// </summary>
        private async Task BulkIndexEntityTypeAsync(
            SearchEntityType entityType,
            CancellationToken cancellationToken)
        {
            var docs = await _builder.BuildDocumentsAsync(cancellationToken);

            docs = docs
                .Where(x => x.EntityType == entityType)
                .ToList();

            await IndexDocumentsAsync(docs, cancellationToken);
        }

        /// <summary>
        /// Indexes documents in batches via the _bulk API, logging any
        /// per-document failures rather than aborting the whole run.
        /// </summary>
        private async Task IndexDocumentsAsync(
            List<ElasticSearchDocument> docs,
            CancellationToken cancellationToken)
        {
            if (docs.Count == 0)
                return;

            var totalIndexed = 0;
            var totalFailed = 0;

            foreach (var batch in docs.Chunk(BatchSize))
            {
                var response = await _client.BulkAsync(b => b
                        .Index(IndexName)
                        .IndexMany(batch, (op, doc) => op.Id(doc.Id)),
                    cancellationToken);

                if (!response.IsValidResponse || response.Errors)
                {
                    var errorItems = response.ItemsWithErrors?.ToList() ?? new();

                    foreach (var item in errorItems)
                    {
                        totalFailed++;
                        _logger.LogError(
                            "Failed to index document {Id}: {Error}",
                            item.Id,
                            item.Error?.Reason ?? "unknown error");
                    }

                    totalIndexed += batch.Length - errorItems.Count;
                }
                else
                {
                    totalIndexed += batch.Length;
                }
            }

            _logger.LogInformation(
                "Bulk indexing complete: {Indexed} indexed, {Failed} failed, {Total} total documents.",
                totalIndexed,
                totalFailed,
                docs.Count);

            await _client.Indices.RefreshAsync(
                IndexName,
                cancellationToken);
        }
    }
}
