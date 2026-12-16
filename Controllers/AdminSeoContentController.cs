using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models;
using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Ganss.Xss;
using System.Threading.Tasks;

namespace SchoolProject.Controllers
{
    [Authorize(Roles = "Admin,Editor")]
    public class AdminSeoContentController : Controller
    {
        private readonly AppDbContext _context;

        public AdminSeoContentController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> Index(string search = "")
        {
            var query = _context.SeoPageContents.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(x =>
                    x.PageName.ToLower().Contains(term) ||
                    x.PageUrl.ToLower().Contains(term));
            }

            var pages = await query
                .OrderBy(x => x.PageName)
                .ToListAsync();

            ViewBag.Search = search;
            return View(pages);
        }

        [HttpGet]
        public IActionResult Create(string pageUrl = "")
        {
            return View("Edit", new SeoPageContent
            {
                PageUrl = NormalizePageUrl(pageUrl),
                IsPublished = false
            });
        }

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var item = await _context.SeoPageContents.FindAsync(id);
            if (item == null) return NotFound();
            return View(item);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(SeoPageContent model)
        {
            var enteredUrl = (model.PageUrl ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(enteredUrl))
                ModelState.AddModelError(nameof(model.PageUrl), "Enter the URL path of an existing public page.");

            model.PageUrl = NormalizePageUrl(enteredUrl);

            // Rich-text fields are stored as sanitized HTML, not HTML-encoded text.
            model.IntroContent = SanitizeEditorHtml(model.IntroContent);
            model.MainContent = SanitizeEditorHtml(model.MainContent);
            model.BottomContent = SanitizeEditorHtml(model.BottomContent);
            model.FaqContent = SanitizeEditorHtml(model.FaqContent);

            if (model.PageUrl == "/")
                ModelState.AddModelError(nameof(model.PageUrl), "Enter an existing page path, not the site root.");

            var duplicate = await _context.SeoPageContents.AnyAsync(x =>
                x.PageUrl == model.PageUrl &&
                x.SeoPageContentId != model.SeoPageContentId);

            if (duplicate)
                ModelState.AddModelError(nameof(model.PageUrl), "SEO content already exists for this URL.");

            if (!ModelState.IsValid)
                return View("Edit", model);

            var now = DateTime.UtcNow;

            if (model.SeoPageContentId == 0)
            {
                model.CreatedAt = now;
                model.UpdatedAt = now;
                _context.SeoPageContents.Add(model);
            }
            else
            {
                var existing = await _context.SeoPageContents
                    .FirstOrDefaultAsync(x => x.SeoPageContentId == model.SeoPageContentId);

                if (existing == null) return NotFound();

                existing.PageUrl = model.PageUrl;
                existing.PageName = model.PageName;
                existing.MetaTitle = model.MetaTitle;
                existing.MetaDescription = model.MetaDescription;
                existing.CanonicalUrl = model.CanonicalUrl;
                existing.H1Heading = model.H1Heading;
                existing.IntroContent = model.IntroContent;
                existing.MainContent = model.MainContent;
                existing.BottomContent = model.BottomContent;
                existing.FaqContent = model.FaqContent;
                existing.IsPublished = model.IsPublished;
                existing.UpdatedAt = now;
            }

            await _context.SaveChangesAsync();
            TempData["Success"] = model.IsPublished
                ? "SEO content saved and published."
                : "SEO content saved as draft.";

            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var item = await _context.SeoPageContents.FindAsync(id);
            if (item == null) return NotFound();

            _context.SeoPageContents.Remove(item);
            await _context.SaveChangesAsync();
            TempData["Success"] = "SEO content deleted.";
            return RedirectToAction(nameof(Index));
        }

        private static string? SanitizeEditorHtml(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            var html = value.Trim();
            // Repair existing records pasted/saved as &lt;h2&gt;...&lt;/h2&gt;.
            // Decode once only when the value has encoded tag delimiters and no real HTML tag.
            if (!html.Contains('<') &&
                (html.Contains("&lt;", StringComparison.OrdinalIgnoreCase) ||
                 html.Contains("&#60;", StringComparison.OrdinalIgnoreCase)))
            {
                html = WebUtility.HtmlDecode(html);
            }

            // The page H1 is supplied separately by H1Heading.
            html = Regex.Replace(html, @"<\s*/?\s*h1\b[^>]*>", string.Empty,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            var sanitizer = new HtmlSanitizer();
            return sanitizer.Sanitize(html);
        }

        private static string NormalizePageUrl(string? url)
        {
            var value = (url ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(value)) return string.Empty;
            if (!value.StartsWith("/")) value = "/" + value;
            if (value.Length > 1) value = value.TrimEnd('/');
            return value.ToLowerInvariant();
        }
    }
}
