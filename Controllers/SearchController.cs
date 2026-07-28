using Microsoft.AspNetCore.Mvc;
using SchoolProject.Models.Search;
using SchoolProject.Services.Elasticsearch.Interfaces;

namespace SchoolProject.Controllers
{
    public class SearchController : Controller
    {
        private const int PageSize = 25;

        private readonly IElasticQueryService _elasticQueryService;
        private readonly IQueryIntentParser _intentParser;

        public SearchController(
            IElasticQueryService elasticQueryService,
            IQueryIntentParser intentParser)
        {
            _elasticQueryService = elasticQueryService;
            _intentParser = intentParser;
        }

        public async Task<IActionResult> Index(string q, int page = 1, CancellationToken cancellationToken = default)
        {
            q = (q ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(q))
            return View("IndexV2", new SearchPageViewModel
            {
                Query = "",
                TotalResults = 0,
                CollegeCount = 0,
                CourseCount = 0,
                SchoolCount = 0,
                Results = new List<SearchResultViewModel>()
            });

            page = page < 1 ? 1 : page;

            // "engineering colleges bangalore" -> entity type College, city
            // "bangalore", leaving "engineering" as the actual relevance
            // query. Anything not recognized just passes through untouched
            // as free text.
            var intent = await _intentParser.ParseAsync(q, cancellationToken);

            var request = new ElasticSearchRequest
            {
                Query = intent.RemainingQuery,
                Page = page,
                Size = PageSize,
                DocType = intent.EntityType?.ToString(),
                CitySlug = intent.CitySlug,
                SyllabusSlug = intent.SyllabusSlug
            };

            // A single Elasticsearch query now does everything the old code
            // needed four separate SQL-based services (School/College/Course/
            // Specialization) plus a manual GroupBy-and-merge pass to
            // accomplish: full-text matching, relevance + boost ranking,
            // pagination, and per-type counts. The search index already has
            // one canonical, fully-populated document per entity, so there's
            // no duplicate-result merging to do here anymore.
            var result = await _elasticQueryService.SearchAsync(request, cancellationToken);

            // Keep showing the person's original typed query in the page
            // header/title, even though the actual ES query text may have
            // been narrowed down by the intent parser above.
            var pageModel = new SearchPageViewModel
            {
                Query = q,

                TotalResults = result.Total,

                CollegeCount = (int)result.FacetCounts.GetValueOrDefault(nameof(SearchEntityType.College)),

                SchoolCount = (int)result.FacetCounts.GetValueOrDefault(nameof(SearchEntityType.School)),

                CourseCount = (int)result.FacetCounts.GetValueOrDefault(nameof(SearchEntityType.Course)),

                Results = result.Results
            };

            return View("IndexV2", pageModel);
        }

        [HttpGet]
        public async Task<IActionResult> AutoComplete(string term, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(term))
                return Json(new List<object>());

            var suggestions = await _elasticQueryService.AutoCompleteAsync(term.Trim(), 10, cancellationToken);

            var results = suggestions.Select(s => new
            {
                label = s.Label,
                value = s.Value,
                url = s.Url
            });

            return Json(results);
        }
    }
}

