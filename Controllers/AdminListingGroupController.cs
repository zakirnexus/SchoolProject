using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Courses;
using System.Text.RegularExpressions;

namespace SchoolProject.Controllers
{
    // Manages tb_course_listing_groups and tb_course_listing_group_courses.
    // A group makes /{group-slug}-colleges-in-{city} (or -coaching-in-) list colleges that
    // offer ANY of the group's courses, e.g. design = B.Des + M.Des.
    [Authorize(Roles = "Admin,Editor")]
    public class AdminListingGroupController : Controller
    {
        private readonly AppDbContext _context;

        public AdminListingGroupController(AppDbContext context)
        {
            _context = context;
        }

        public IActionResult Index()
        {
            var groups = _context.CourseListingGroups
                .AsNoTracking()
                .OrderBy(g => g.GroupName)
                .ToList();

            var links = _context.CourseListingGroupCourses.AsNoTracking().ToList();

            var courseNames = _context.Courses
                .AsNoTracking()
                .Select(c => new { c.CourseId, c.CourseName })
                .ToDictionary(c => c.CourseId, c => c.CourseName ?? string.Empty);

            var specLinks = _context.CourseListingGroupSpecializations.AsNoTracking().ToList();
            var specIds = specLinks.Select(l => l.SpecializationId).Distinct().ToList();
            var specNames = _context.Specializations
                .AsNoTracking()
                .Where(s => specIds.Contains(s.SpecializationId))
                .Select(s => new { s.SpecializationId, s.SpecializationName, s.Course!.CourseName })
                .ToDictionary(s => s.SpecializationId, s => s.CourseName + " - " + s.SpecializationName);

            var rows = groups.Select(g => new ListingGroupRow
            {
                Group = g,
                CourseNames = links
                    .Where(l => l.GroupId == g.GroupId)
                    .Select(l => courseNames.TryGetValue(l.CourseId, out var name) ? name : "#" + l.CourseId)
                    .Concat(specLinks
                        .Where(l => l.GroupId == g.GroupId)
                        .Select(l => specNames.TryGetValue(l.SpecializationId, out var name) ? name : "#" + l.SpecializationId))
                    .OrderBy(n => n)
                    .ToList()
            }).ToList();

            return View(rows);
        }

        [HttpGet]
        public IActionResult Create()
        {
            var model = new ListingGroupAdminViewModel { IsActive = true, IsCoaching = false };
            PrepareForm(model, "Create", "Add Listing Group");
            return View("Form", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Create(ListingGroupAdminViewModel model)
        {
            model.CourseIds ??= new List<int>();
            model.SpecializationIds ??= new List<int>();
            var warnings = Validate(model, null);

            if (!ModelState.IsValid)
            {
                PrepareForm(model, "Create", "Add Listing Group");
                return View("Form", model);
            }

            var group = new CourseListingGroup
            {
                GroupName = model.GroupName,
                GroupSlug = model.GroupSlug!,
                IsActive = model.IsActive,
                IsCoaching = model.IsCoaching
            };

            _context.CourseListingGroups.Add(group);
            _context.SaveChanges(); // generates GroupId

            _context.CourseListingGroupCourses.AddRange(
                model.CourseIds.Distinct().Select(id => new CourseListingGroupCourse
                {
                    GroupId = group.GroupId,
                    CourseId = id
                }));
            _context.CourseListingGroupSpecializations.AddRange(
                model.SpecializationIds.Distinct().Select(id => new CourseListingGroupSpecialization
                {
                    GroupId = group.GroupId,
                    SpecializationId = id
                }));
            _context.SaveChanges();

            TempData["Success"] = "Listing group created successfully.";
            if (warnings.Count > 0) TempData["Warning"] = string.Join(" ", warnings);
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public IActionResult Edit(int id)
        {
            var group = _context.CourseListingGroups.AsNoTracking().FirstOrDefault(g => g.GroupId == id);
            if (group == null)
                return NotFound();

            var model = new ListingGroupAdminViewModel
            {
                GroupId = group.GroupId,
                GroupName = group.GroupName,
                GroupSlug = group.GroupSlug,
                IsActive = group.IsActive,
                IsCoaching = group.IsCoaching,
                CourseIds = _context.CourseListingGroupCourses
                    .AsNoTracking()
                    .Where(l => l.GroupId == id)
                    .Select(l => l.CourseId)
                    .ToList(),
                SpecializationIds = _context.CourseListingGroupSpecializations
                    .AsNoTracking()
                    .Where(l => l.GroupId == id)
                    .Select(l => l.SpecializationId)
                    .ToList()
            };

            PrepareForm(model, "Edit", "Edit Listing Group");
            return View("Form", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Edit(ListingGroupAdminViewModel model)
        {
            var existing = _context.CourseListingGroups.FirstOrDefault(g => g.GroupId == model.GroupId);
            if (existing == null)
                return NotFound();

            model.CourseIds ??= new List<int>();
            model.SpecializationIds ??= new List<int>();
            var warnings = Validate(model, model.GroupId);

            if (!ModelState.IsValid)
            {
                PrepareForm(model, "Edit", "Edit Listing Group");
                return View("Form", model);
            }

            existing.GroupName = model.GroupName;
            existing.GroupSlug = model.GroupSlug!;
            existing.IsActive = model.IsActive;
            existing.IsCoaching = model.IsCoaching;

            var oldLinks = _context.CourseListingGroupCourses.Where(l => l.GroupId == model.GroupId).ToList();
            _context.CourseListingGroupCourses.RemoveRange(oldLinks);
            _context.CourseListingGroupCourses.AddRange(
                model.CourseIds.Distinct().Select(id => new CourseListingGroupCourse
                {
                    GroupId = model.GroupId,
                    CourseId = id
                }));

            var oldSpecLinks = _context.CourseListingGroupSpecializations.Where(l => l.GroupId == model.GroupId).ToList();
            _context.CourseListingGroupSpecializations.RemoveRange(oldSpecLinks);
            _context.CourseListingGroupSpecializations.AddRange(
                model.SpecializationIds.Distinct().Select(id => new CourseListingGroupSpecialization
                {
                    GroupId = model.GroupId,
                    SpecializationId = id
                }));

            _context.SaveChanges();

            TempData["Success"] = "Listing group updated successfully.";
            if (warnings.Count > 0) TempData["Warning"] = string.Join(" ", warnings);
            return RedirectToAction(nameof(Index));
        }

        // Soft delete: the group and its courses are kept, but the public URL stops resolving.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(int id)
        {
            var group = _context.CourseListingGroups.Find(id);
            if (group != null)
            {
                group.IsActive = false;
                _context.SaveChanges();
                TempData["Success"] = "Listing group deactivated successfully.";
            }

            return RedirectToAction(nameof(Index));
        }

        private void PrepareForm(ListingGroupAdminViewModel model, string formAction, string pageTitle)
        {
            var selected = model.CourseIds ?? new List<int>();

            ViewBag.CourseOptions = _context.Courses
                .AsNoTracking()
                .Where(c => c.IsActive || selected.Contains(c.CourseId))
                .OrderBy(c => c.CourseName)
                .Select(c => new ListingGroupCourseOption
                {
                    CourseId = c.CourseId,
                    Name = c.CourseName ?? string.Empty,
                    Slug = c.CourseSlug,
                    IsCoaching = c.IsCoaching,
                    IsActive = c.IsActive
                })
                .ToList();

            var selectedSpecs = model.SpecializationIds ?? new List<int>();

            ViewBag.SpecializationOptions = _context.Specializations
                .AsNoTracking()
                .Where(s => (s.IsActive && !s.IsDeprecated) || selectedSpecs.Contains(s.SpecializationId))
                .OrderBy(s => s.Course!.CourseName)
                .ThenBy(s => s.SpecializationName)
                .Select(s => new ListingGroupSpecializationOption
                {
                    SpecializationId = s.SpecializationId,
                    Name = s.Course!.CourseName + " - " + s.SpecializationName
                })
                .ToList();

            ViewBag.FormAction = formAction;
            ViewBag.PageTitle = pageTitle;
        }

        // Adds model errors for anything that would break the public page, and returns
        // non-blocking warnings.
        private List<string> Validate(ListingGroupAdminViewModel model, int? currentGroupId)
        {
            var warnings = new List<string>();

            model.GroupName = (model.GroupName ?? string.Empty).Trim();
            model.GroupSlug = GenerateSlug(string.IsNullOrWhiteSpace(model.GroupSlug) ? model.GroupName : model.GroupSlug);
            ModelState.Remove(nameof(model.GroupSlug));

            if (string.IsNullOrWhiteSpace(model.GroupSlug))
            {
                ModelState.AddModelError(nameof(model.GroupSlug), "Enter a valid slug.");
            }
            else
            {
                var slug = model.GroupSlug.ToLowerInvariant();

                var groupExists = _context.CourseListingGroups.Any(g =>
                    g.GroupSlug.ToLower() == slug &&
                    (!currentGroupId.HasValue || g.GroupId != currentGroupId.Value));

                if (groupExists)
                {
                    ModelState.AddModelError(nameof(model.GroupSlug), "This slug is already used by another listing group.");
                }
                else if (_context.CoursePages.Any(p => p.PageSlug != null && p.PageSlug.ToLower() == slug))
                {
                    ModelState.AddModelError(nameof(model.GroupSlug), "A course page already uses this slug. Groups take priority over course pages, so it would be hidden. Choose another slug.");
                }
                else if (_context.Courses.Any(c => c.CourseSlug != null && c.CourseSlug.ToLower() == slug))
                {
                    warnings.Add("The slug '" + slug + "' also matches a course slug. The group will take priority over that course's own page.");
                }
            }

            if (model.CourseIds.Count == 0 && model.SpecializationIds.Count == 0)
            {
                ModelState.AddModelError(nameof(model.CourseIds), "Select at least one course or specialization.");
                return warnings;
            }

            var ids = model.CourseIds.Distinct().ToList();
            var specIds = model.SpecializationIds.Distinct().ToList();
            var specCourseIds = _context.Specializations
                .AsNoTracking()
                .Where(s => specIds.Contains(s.SpecializationId))
                .Select(s => s.CourseId)
                .ToList();

            if (specCourseIds.Count != specIds.Count)
            {
                ModelState.AddModelError(nameof(model.CourseIds), "One or more selected specializations were not found.");
            }

            // Includes the parent courses of selected specializations, for the coaching check.
            var allCourseIds = ids.Union(specCourseIds).ToList();
            var courses = _context.Courses
                .AsNoTracking()
                .Where(c => allCourseIds.Contains(c.CourseId))
                .Select(c => new { c.CourseId, c.CourseName, c.IsCoaching })
                .ToList();

            if (courses.Count != allCourseIds.Count)
            {
                ModelState.AddModelError(nameof(model.CourseIds), "One or more selected courses were not found.");
            }

            // The public route only loads group courses whose IsCoaching flag matches the URL type
            // (…-colleges-in-… vs …-coaching-in-…); a mismatch leaves the page empty or a 404.
            var mismatched = courses.Where(c => c.IsCoaching != model.IsCoaching).ToList();
            if (mismatched.Count > 0)
            {
                var names = string.Join(", ", mismatched.Select(c => c.CourseName));
                ModelState.AddModelError(nameof(model.CourseIds),
                    "These courses are flagged coaching = " + (model.IsCoaching ? "No" : "Yes") +
                    " but this group is coaching = " + (model.IsCoaching ? "Yes" : "No") + ": " + names +
                    ". Fix the flag on the course (Admin Course), or change the group setting.");
            }

            return warnings;
        }

        private static string GenerateSlug(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var slug = value.Trim().ToLowerInvariant()
                .Replace("&", "and")
                .Replace("/", "-");

            slug = Regex.Replace(slug, @"[^a-z0-9\s-]", "");
            slug = Regex.Replace(slug, @"\s+", "-");
            slug = Regex.Replace(slug, @"-+", "-");

            return slug.Trim('-');
        }
    }
}
