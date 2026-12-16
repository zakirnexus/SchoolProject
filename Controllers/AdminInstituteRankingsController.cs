using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Colleges;

namespace SchoolProject.Controllers
{
    [Authorize(Roles = "Admin,Editor")]
    public class AdminInstituteRankingsController : Controller
    {
        private readonly AppDbContext _context;

        public AdminInstituteRankingsController(AppDbContext context) => _context = context;

        public async Task<IActionResult> Index(int? categoryId, int? year)
        {
            var query = _context.InstituteRankings.AsNoTracking()
                .Include(r => r.College)
                .Include(r => r.Category!).ThenInclude(c => c.Agency)
                .AsQueryable();

            if (categoryId.HasValue) query = query.Where(r => r.CategoryId == categoryId);
            if (year.HasValue) query = query.Where(r => r.RankYear == year);

            await LoadCategories(categoryId);
            ViewBag.Year = year;

            return View(await query
                .OrderByDescending(r => r.RankYear)
                .ThenBy(r => r.CategoryId)
                .ThenBy(r => r.RankFrom)
                .Take(500)
                .ToListAsync());
        }

        // One form for both add (no id) and edit
        [HttpGet]
        public async Task<IActionResult> Edit(int? id)
        {
            var model = id == null
                ? new InstituteRanking { RankYear = (short)DateTime.Now.Year }
                : await _context.InstituteRankings.FindAsync(id.Value);
            if (model == null) return NotFound();

            // A stored exact rank shows as a blank "to" box
            if (id != null && model.RankTo == model.RankFrom) model.RankTo = null;

            await LoadLists(model);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(InstituteRanking model)
        {
            model.RankTo ??= model.RankFrom;

            if (model.RankTo < model.RankFrom)
                ModelState.AddModelError(nameof(model.RankTo), "\"Rank to\" cannot be lower than \"Rank from\".");

            bool duplicate = await _context.InstituteRankings.AnyAsync(r =>
                r.RankingId != model.RankingId &&
                r.InstituteId == model.InstituteId &&
                r.CategoryId == model.CategoryId &&
                r.RankYear == model.RankYear &&
                r.Scope == model.Scope);
            if (duplicate)
                ModelState.AddModelError("", "This college already has a rank for that category, year and scope.");

            if (!ModelState.IsValid)
            {
                await LoadLists(model);
                return View(model);
            }

            _context.Update(model);   // inserts when RankingId is 0
            await _context.SaveChangesAsync();
            TempData["Message"] = "Rank saved.";
            return RedirectToAction(nameof(Index), new { categoryId = model.CategoryId, year = model.RankYear });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var row = await _context.InstituteRankings.FindAsync(id);
            if (row != null)
            {
                _context.Remove(row);
                await _context.SaveChangesAsync();
                TempData["Message"] = "Rank deleted.";
            }
            return RedirectToAction(nameof(Index));
        }

        private async Task LoadCategories(int? selected)
        {
            var categories = await _context.RankingCategories.AsNoTracking()
                .Include(c => c.Agency)
                .OrderBy(c => c.Agency!.Name).ThenBy(c => c.Name)
                .ToListAsync();

            ViewBag.Categories = categories.Select(c => new SelectListItem(
                $"{c.Agency!.Name}: {c.Name}", c.CategoryId.ToString(), c.CategoryId == selected)).ToList();
        }

        private async Task LoadLists(InstituteRanking model)
        {
            await LoadCategories(model.CategoryId);

            ViewBag.Colleges = await _context.Colleges.AsNoTracking()
                .OrderBy(c => c.InstituteName)
                .Select(c => new SelectListItem(c.InstituteName, c.InstituteId.ToString()))
                .ToListAsync();
        }
    }
}
