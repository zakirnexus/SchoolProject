using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SchoolProject.Controllers
{
    [Route("")]
    public class DirectoryPagesController : Controller
    {
        private readonly AppDbContext _context;

        public DirectoryPagesController(AppDbContext context)
        {
            _context = context;
        }
        [HttpGet("courses")]
        public async Task<IActionResult> Courses()
        {
            await ApplySeoContentAsync("/courses");
            return View("Courses");
        }

        [HttpGet("coaching")]
        public async Task<IActionResult> Coaching()
        {
            await ApplySeoContentAsync("/coaching");

            return View("Coaching");
        }

        [HttpGet("distance-education")]
        public async Task<IActionResult> DistanceEducation()
        {
            // The existing database does not have a delivery-mode column/table.
            // Identify distance-education providers from their institute names.
            // Keep this query broad enough to include correspondence and open universities.
            var institutes = await _context.Colleges
                .AsNoTracking()
                .Where(c => c.IsActive && c.InstituteName != null &&
                    (EF.Functions.Like(c.InstituteName, "%distance%") ||
                     EF.Functions.Like(c.InstituteName, "%correspondence%") ||
                     EF.Functions.Like(c.InstituteName, "%open university%")))
                .OrderByDescending(c => c.IsSponsored)
                .ThenByDescending(c => c.ListingRank ?? 0)
                .ThenBy(c => c.InstituteName)
                .Select(c => new DistanceInstitute(
                    c.InstituteId,
                    c.InstituteName!,
                    c.InstituteSlug,
                    c.Logo,
                    c.Address,
                    c.Estd,
                    c.Accreditation,
                    c.NaacGrade,
                    c.IsSponsored))
                .ToListAsync();

            await ApplySeoContentAsync("/distance-education");

            return View("DistanceEducation", institutes);
        }


        // Loads the admin "SEO Content Manager" row whose Page URL matches this page and puts its
        // fields into ViewData/ViewBag. Add a call to this for any new directory page.
        private async Task ApplySeoContentAsync(string pageUrl)
        {
            // Tolerate case, surrounding spaces and a trailing slash in the stored Page URL.
            var url = pageUrl.Trim().ToLower();
            var page = await _context.SeoPageContents
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.IsPublished && x.PageUrl != null &&
                    (x.PageUrl.Trim().ToLower() == url ||
                     x.PageUrl.Trim().ToLower() == url + "/"));

            if (page == null) return;

            if (!string.IsNullOrWhiteSpace(page.MetaTitle))
                ViewData["Title"] = page.MetaTitle;
            if (!string.IsNullOrWhiteSpace(page.MetaDescription))
                ViewData["Description"] = page.MetaDescription;
            if (!string.IsNullOrWhiteSpace(page.H1Heading))
                ViewBag.H1Heading = page.H1Heading;
            if (!string.IsNullOrWhiteSpace(page.CanonicalUrl))
                ViewBag.Canonical = page.CanonicalUrl;

            // Rich-text fields are sanitized by the SEO Content Manager on save.
            ViewBag.IntroContent = page.IntroContent;
            ViewBag.MainContent = page.MainContent;
            ViewBag.BottomContent = page.BottomContent;
            ViewBag.FaqContent = page.FaqContent;
        }
    }

    public record DistanceInstitute(
        int InstituteId,
        string Name,
        string? Slug,
        string? Logo,
        string? Address,
        string? Established,
        string? Accreditation,
        string? NaacGrade,
        bool IsSponsored);
}
