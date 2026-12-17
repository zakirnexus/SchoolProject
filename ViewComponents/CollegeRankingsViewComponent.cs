using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;

namespace SchoolProject.ViewComponents
{
    public class CollegeRankingsViewComponent : ViewComponent
    {
        private readonly AppDbContext _context;

        public CollegeRankingsViewComponent(AppDbContext context) => _context = context;

        public async Task<IViewComponentResult> InvokeAsync(int instituteId, string? category = null, int? year = null)
        {
            // Listing cards pass a category: show only the rank used for sorting
            if (category != null)
            {
                var rank = await _context.InstituteRankings.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.InstituteId == instituteId &&
                        r.Category!.Agency!.Name == "NIRF" && r.Category.Name == category &&
                        r.Scope == "National" && r.RankYear == year);

                if (rank == null) return Content(string.Empty);

                ViewBag.Category = category;
                return View("Badge", rank);
            }

            var all = await _context.InstituteRankings.AsNoTracking()
                .Include(r => r.Category!).ThenInclude(c => c.Agency)
                .Where(r => r.InstituteId == instituteId)
                .ToListAsync();

            if (all.Count == 0) return Content(string.Empty);

            // Latest year only, for each category and scope; NIRF first
            var latest = all
                .GroupBy(r => new { r.CategoryId, r.Scope })
                .Select(g => g.OrderByDescending(r => r.RankYear).First())
                .OrderBy(r => r.Category!.Agency!.Name == "NIRF" ? 0 : 1)
                .ThenBy(r => r.Category!.Agency!.Name)
                .ThenBy(r => r.Category!.Name)
                .ToList();

            return View(latest);
        }
    }
}
