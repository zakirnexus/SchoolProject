using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Courses;
using System.Text.RegularExpressions;

namespace SchoolProject.Controllers
{
    [Authorize(Roles = "Admin,Editor")]
    public class AdminCoursePageController : Controller
    {
        private readonly AppDbContext _context;

        public AdminCoursePageController(AppDbContext context)
        {
            _context = context;
        }

        // Lists the page-slug records in tb_course_pages.
        // Example slugs: swimming, tennis, badminton, sports.
        public IActionResult Index()
        {
            var pages = _context.CoursePages
                .AsNoTracking()
                .Include(p => p.Course)
                .Include(p => p.Specialization)
                .OrderBy(p => p.Course != null ? p.Course.CourseName : "")
                .ThenBy(p => p.PageSlug)
                .ToList();

            return View(pages);
        }

        [HttpGet]
        public IActionResult Create(int? courseId = null, string? pageSlug = null)
        {
            var model = new CoursePageAdminViewModel
            {
                CourseId = courseId ?? 0,
                PageSlug = pageSlug,
                IsActive = true,
                IsCoaching = false
            };

            // Start from the course's current flag so saving never flips a non-coaching
            // course (design, engineering, ...) to coaching by accident.
            if (model.CourseId > 0)
            {
                model.IsCoaching = _context.Courses
                    .AsNoTracking()
                    .Where(c => c.CourseId == model.CourseId)
                    .Select(c => c.IsCoaching)
                    .FirstOrDefault();
            }

            LoadDropdowns(model.CourseId > 0 ? model.CourseId : null);
            ViewBag.FormAction = nameof(Create);
            ViewBag.PageTitle = "Add Course Page";

            return View("Form", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Create(CoursePageAdminViewModel model)
        {
            NormalizeAndValidate(model);

            if (!ModelState.IsValid)
            {
                LoadDropdowns(model.CourseId > 0 ? model.CourseId : null, model.SpecializationId);
                ViewBag.FormAction = nameof(Create);
                ViewBag.PageTitle = "Add Course Page";
                return View("Form", model);
            }

            var page = new CoursePage
            {
                CourseId = model.CourseId,
                SpecializationId = model.SpecializationId,
                PageSlug = model.PageSlug,
                DisplayName = model.DisplayName,
                IsActive = model.IsActive
            };

            _context.CoursePages.Add(page);

            // Coaching routes check the linked course's IsCoaching flag.
            var course = _context.Courses.First(c => c.CourseId == model.CourseId);
            course.IsCoaching = model.IsCoaching;

            _context.SaveChanges();

            TempData["Success"] = "Course page created successfully.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public IActionResult Edit(int id)
        {
            var page = _context.CoursePages
                .Include(p => p.Course)
                .FirstOrDefault(p => p.PageId == id);

            if (page == null)
                return NotFound();

            var model = new CoursePageAdminViewModel
            {
                PageId = page.PageId,
                CourseId = page.CourseId,
                SpecializationId = page.SpecializationId,
                PageSlug = page.PageSlug,
                DisplayName = page.DisplayName,
                IsActive = page.IsActive,
                IsCoaching = page.Course?.IsCoaching ?? true
            };

            LoadDropdowns(model.CourseId, model.SpecializationId);
            ViewBag.FormAction = nameof(Edit);
            ViewBag.PageTitle = "Edit Course Page";

            return View("Form", model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Edit(CoursePageAdminViewModel model)
        {
            var existing = _context.CoursePages
                .FirstOrDefault(p => p.PageId == model.PageId);

            if (existing == null)
                return NotFound();

            var id = model.PageId;
            NormalizeAndValidate(model, id);

            if (!ModelState.IsValid)
            {
                LoadDropdowns(model.CourseId > 0 ? model.CourseId : null, model.SpecializationId);
                ViewBag.FormAction = nameof(Edit);
                ViewBag.PageTitle = "Edit Course Page";
                return View("Form", model);
            }

            existing.CourseId = model.CourseId;
            existing.SpecializationId = model.SpecializationId;
            existing.PageSlug = model.PageSlug;
            existing.DisplayName = model.DisplayName;
            existing.IsActive = model.IsActive;

            var course = _context.Courses.First(c => c.CourseId == model.CourseId);
            course.IsCoaching = model.IsCoaching;

            _context.SaveChanges();

            TempData["Success"] = "Course page updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        // Soft delete: the page record is retained but removed from active resolution.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Delete(int id)
        {
            var page = _context.CoursePages.Find(id);

            if (page != null)
            {
                page.IsActive = false;
                _context.SaveChanges();
                TempData["Success"] = "Course page deactivated successfully.";
            }

            return RedirectToAction(nameof(Index));
        }

        // Used by the form to refresh the specialization list when the course changes.
        [HttpGet]
        public IActionResult GetSpecializations(int courseId)
        {
            var specializations = _context.Specializations
                .AsNoTracking()
                .Where(s => s.IsActive && s.CourseId == courseId)
                .OrderBy(s => s.SpecializationName)
                .Select(s => new
                {
                    id = s.SpecializationId,
                    name = s.SpecializationName
                })
                .ToList();

            // The form also uses the course's current coaching flag to pre-fill its switch.
            var isCoaching = _context.Courses
                .AsNoTracking()
                .Where(c => c.CourseId == courseId)
                .Select(c => c.IsCoaching)
                .FirstOrDefault();

            return Json(new { isCoaching, specializations });
        }

        private void LoadDropdowns(int? selectedCourseId = null, int? selectedSpecializationId = null)
        {
            var courses = _context.Courses
                .AsNoTracking()
                .Where(c => c.IsActive || (selectedCourseId.HasValue && c.CourseId == selectedCourseId.Value))
                .OrderBy(c => c.CourseName)
                .ToList();

            ViewBag.Courses = new SelectList(
                courses,
                nameof(Course.CourseId),
                nameof(Course.CourseName),
                selectedCourseId);

            var specializations = _context.Specializations
                .AsNoTracking()
                .Where(s =>
                    (!selectedCourseId.HasValue || s.CourseId == selectedCourseId.Value) &&
                    (s.IsActive || (selectedSpecializationId.HasValue && s.SpecializationId == selectedSpecializationId.Value)))
                .OrderBy(s => s.SpecializationName)
                .ToList();

            ViewBag.Specializations = new SelectList(
                specializations,
                nameof(Specialization.SpecializationId),
                nameof(Specialization.SpecializationName),
                selectedSpecializationId);
        }

        private void NormalizeAndValidate(CoursePageAdminViewModel model, int? currentPageId = null)
        {
            model.DisplayName = string.IsNullOrWhiteSpace(model.DisplayName) ? null : model.DisplayName.Trim();

            if (model.CourseId <= 0)
            {
                ModelState.AddModelError(nameof(model.CourseId), "Select a course.");
                return;
            }

            var course = _context.Courses
                .AsNoTracking()
                .FirstOrDefault(c => c.CourseId == model.CourseId);

            if (course == null)
            {
                ModelState.AddModelError(nameof(model.CourseId), "The selected course was not found.");
                return;
            }

            var slugSource = string.IsNullOrWhiteSpace(model.PageSlug)
                ? (course.CourseSlug ?? course.CourseName)
                : model.PageSlug;

            model.PageSlug = GenerateSlug(slugSource);
            ModelState.Remove(nameof(model.PageSlug));

            if (string.IsNullOrWhiteSpace(model.PageSlug))
            {
                ModelState.AddModelError(nameof(model.PageSlug), "Enter a valid page slug.");
            }
            else
            {
                var normalizedSlug = model.PageSlug.ToLowerInvariant();
                var slugExists = _context.CoursePages.Any(p =>
                    p.PageSlug != null &&
                    p.PageSlug.ToLower() == normalizedSlug &&
                    (!currentPageId.HasValue || p.PageId != currentPageId.Value));

                if (slugExists)
                {
                    ModelState.AddModelError(nameof(model.PageSlug), "This page slug is already assigned to another course page.");
                }
                else if (_context.CourseListingGroups.Any(g => g.GroupSlug.ToLower() == normalizedSlug))
                {
                    // Listing groups are resolved before course pages, so the group would hide this page.
                    ModelState.AddModelError(nameof(model.PageSlug), "This slug is already used by a listing group, which takes priority over course pages.");
                }
                else if (_context.Courses.Any(c => c.CourseId != model.CourseId &&
                                                   c.CourseSlug != null &&
                                                   c.CourseSlug.ToLower() == normalizedSlug))
                {
                    ModelState.AddModelError(nameof(model.PageSlug), "This slug matches the slug of a different course and would hide that course's page.");
                }
            }

            if (model.SpecializationId.HasValue)
            {
                var specializationExists = _context.Specializations.Any(s =>
                    s.SpecializationId == model.SpecializationId.Value &&
                    s.CourseId == model.CourseId);

                if (!specializationExists)
                {
                    ModelState.AddModelError(nameof(model.SpecializationId), "Select a specialization belonging to the chosen course.");
                }
            }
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
