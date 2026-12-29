using Ganss.Xss;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Colleges;
using System.Text.Json;

namespace SchoolProject.Controllers
{
    public record TopList(string Category, string Slug, string AllPath);

    public class TopCollegesController : Controller
    {
        private readonly AppDbContext _context;

        public TopCollegesController(AppDbContext context) => _context = context;

        // For another subject, add one route like this one
        [HttpGet("top-engineering-colleges-in-bangalore")]
        public Task<IActionResult> Engineering(int? locality, string? nsewc, int? coedId, int? ownershipId) =>
            Show(new TopList("Engineering", "top-engineering", "/engineering-colleges-in-bangalore"),
                 locality, nsewc, coedId, ownershipId);

        private async Task<IActionResult> Show(
            TopList list, int? locality, string? nsewc, int? coedId, int? ownershipId)
        {
            var city = await _context.Cities.AsNoTracking()
                .FirstOrDefaultAsync(c => c.CitySlug == "bangalore" || c.CityName == "Bengaluru");
            if (city == null) return NotFound();

            var nirf = _context.InstituteRankings.AsNoTracking().Where(r =>
                r.Category!.Agency!.Name == "NIRF" &&
                r.Category.Name == list.Category && r.Scope == "National");

            var year = await nirf.MaxAsync(r => (short?)r.RankYear);
            if (year == null) return NotFound();

            var ranks = await nirf.Where(r => r.RankYear == year)
                .ToDictionaryAsync(r => r.InstituteId, r => r.RankFrom);
            var ids = ranks.Keys.ToList();

            var all = (await _context.Colleges.AsNoTracking()
                    .Include(c => c.City)
                    .Include(c => c.Locality)
                    .Include(c => c.Coed)
                    .Include(c => c.Ownership)
                    .Include(c => c.CollegeCourses!).ThenInclude(cc => cc.Course)
                    .Include(c => c.CollegeCourses!).ThenInclude(cc => cc.SpecializationNav)
                    .Where(c => ids.Contains(c.InstituteId) && c.IsActive && c.CityId == city.CityId)
                    .AsSplitQuery()
                    .ToListAsync())
                .OrderBy(c => ranks[c.InstituteId]).ThenBy(c => c.InstituteName)
                .ToList();
            if (all.Count == 0) return NotFound();

            // Same filters as the main listing
            var shown = all.Where(c =>
                    (locality == null || c.LocalityId == locality) &&
                    (nsewc == null || string.Equals(c.Locality?.Nsewc, nsewc, StringComparison.OrdinalIgnoreCase)) &&
                    (coedId == null || c.CoedId == coedId) &&
                    (ownershipId == null || c.InstOwnershipId == ownershipId))
                .ToList();
            bool filtered = locality != null || nsewc != null || coedId != null || ownershipId != null;

            // Left filter panel (its links are built from Course and City)
            ViewBag.ShowFilterPanel = true;
            ViewBag.Course = list.Slug;
            ViewBag.City = "bangalore";
            ViewBag.Localities = all.Where(c => c.Locality != null)
                .Select(c => new { c.Locality!.LocalityId, c.Locality.LocalityName })
                .Distinct().OrderBy(l => l.LocalityName).ToList();
            ViewBag.NsewcOptions = all.Where(c => !string.IsNullOrEmpty(c.Locality?.Nsewc))
                .Select(c => c.Locality!.Nsewc!.ToLower()).Distinct().ToList();
            ViewBag.CoedOptions = all.Where(c => c.Coed != null)
                .Select(c => new { c.Coed!.CoedId, c.Coed.CoedName }).Distinct().ToList();
            ViewBag.OwnerOptions = all.Where(c => c.Ownership != null)
                .Select(c => new { c.InstOwnershipId, Type = c.Ownership!.InstOwnershipType })
                .Distinct().OrderBy(o => o.Type).ToList();
            ViewBag.SelLocality = locality;
            ViewBag.SelNsewc = nsewc;
            ViewBag.SelCoed = coedId;
            ViewBag.SelOwnership = ownershipId;
            ViewBag.FiltersActive = filtered;

            // Show only this subject's courses on the cards
            var courseIds = await _context.Courses
                .Where(c => c.Category != null && c.Category.CategoryName!.Contains(list.Category))
                .Select(c => c.CourseId).ToArrayAsync();
            ViewBag.CourseIds = courseIds.Length > 0 ? courseIds : null;

            var path = $"/{list.Slug}-colleges-in-bangalore";
            var heading = $"Top {list.Category} Colleges in Bangalore";
            var subject = list.Category.ToLower();

            ViewBag.CourseName = "Top " + list.Category;   // breadcrumb and result count
            ViewBag.CityName = city.CityName;
            ViewBag.TotalRecords = shown.Count;
            ViewBag.TotalPages = 1;
            ViewBag.CurrentPage = 1;
            ViewBag.RankCategory = list.Category;          // NIRF badge on each card
            ViewBag.RankYear = (int)year.Value;

            ViewBag.Title = $"{heading}: NIRF {year} Rankings";
            ViewBag.Description =
                $"{all.Count} {subject} colleges in Bangalore listed in order of their NIRF {year} all-India rank.";
            ViewBag.Canonical = path;
            ViewBag.H1Heading = $"{heading} (NIRF {year})";

            // Text saved in SEO Content Management for this URL replaces the defaults above
            var seo = await _context.SeoPageContents.AsNoTracking().FirstOrDefaultAsync(x =>
                x.IsPublished && x.PageUrl != null &&
                (x.PageUrl.Trim().ToLower() == path || x.PageUrl.Trim().ToLower() == path + "/"));
            if (seo != null)
            {
                var sanitizer = new HtmlSanitizer();
                string Safe(string? html) =>
                    string.IsNullOrWhiteSpace(html) ? "" : sanitizer.Sanitize(html);

                if (!string.IsNullOrWhiteSpace(seo.MetaTitle)) ViewBag.Title = seo.MetaTitle;
                if (!string.IsNullOrWhiteSpace(seo.MetaDescription)) ViewBag.Description = seo.MetaDescription;
                if (!string.IsNullOrWhiteSpace(seo.H1Heading)) ViewBag.H1Heading = seo.H1Heading;
                if (!string.IsNullOrWhiteSpace(seo.IntroContent)) ViewBag.IntroContent = Safe(seo.IntroContent);
                ViewBag.MainContent = Safe(seo.MainContent);
                ViewBag.FaqContent = Safe(seo.FaqContent);
                ViewBag.BottomContent = Safe(seo.BottomContent);
            }

            if (!filtered)
            {
                var site = $"{Request.Scheme}://{Request.Host}";
                var itemList = new Dictionary<string, object>
                {
                    ["@context"] = "https://schema.org",
                    ["@type"] = "ItemList",
                    ["name"] = heading,
                    ["itemListElement"] = shown.Select((c, i) => new Dictionary<string, object>
                    {
                        ["@type"] = "ListItem",
                        ["position"] = i + 1,
                        ["name"] = c.InstituteName ?? "",
                        ["url"] = $"{site}/institute/{c.InstituteSlug}"
                    }).ToList()
                };
                ViewBag.BottomContent = (ViewBag.BottomContent as string) +
                    $"<script type=\"application/ld+json\">{JsonSerializer.Serialize(itemList)}</script>";
            }

            return View("~/Views/College/Index.cshtml", shown);
        }
    }
}
