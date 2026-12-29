using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Courses;

namespace SchoolProject.Controllers
{
[Authorize(Roles = "Admin,Editor")]
public class AdminCourseController : Controller
{
private readonly AppDbContext _context;

    public AdminCourseController(AppDbContext context)
    {
        _context = context;
    }

    // =====================================================
    // LIST
    // =====================================================
    public IActionResult Index()
    {
        var courses = _context.Courses
            .Include(c => c.Level)
            .Include(c => c.Category)
            .OrderBy(c => c.CourseName)
            .ToList();

        return View(courses);
    }

    // Open the separate admin screen for tb_course_pages mappings.
    public IActionResult Pages()
    {
        return RedirectToAction("Index", "AdminCoursePage");
    }

    // =====================================================
    // CREATE (GET)
    // =====================================================
    public IActionResult Create()
    {
        LoadDropdowns();

        return View(new Course
        {
            IsActive = true
        });
    }

    // =====================================================
    // CREATE (POST)
    // =====================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Create(Course model, string? coreSpecializationName)
    {
        model.CourseId = 0;
        model.CoreSpecializationId = null; // created below, never taken from the form
        coreSpecializationName = coreSpecializationName?.Trim();

        ValidateCourse(model);

        if (coreSpecializationName?.Length > 150)
            ModelState.AddModelError("", "Specialization name is too long (150 characters maximum).");

        if (!ModelState.IsValid)
        {
            LoadDropdowns(null, model.CoreSubjectId);
            return View(model);
        }

        // Course and specialization are saved together or not at all.
        using var transaction = _context.Database.BeginTransaction();

        _context.Courses.Add(model);
        _context.SaveChanges();

        if (!string.IsNullOrEmpty(coreSpecializationName))
        {
            var specialization = new Specialization
            {
                CourseId = model.CourseId,
                SpecializationName = coreSpecializationName,
                SpecializationSlug = GenerateSlug(coreSpecializationName),
                IsActive = true
            };
            _context.Specializations.Add(specialization);
            _context.SaveChanges();

            model.CoreSpecializationId = specialization.SpecializationId;
            _context.SaveChanges();
        }

        transaction.Commit();

        TempData["Success"] = "Course created successfully.";

        return RedirectToAction(nameof(Index));
    }

    // =====================================================
    // EDIT (GET)
    // =====================================================
    public IActionResult Edit(int id)
    {
        var course = _context.Courses.Find(id);

        if (course == null)
            return NotFound();

        LoadDropdowns(course.CourseId, course.CoreSubjectId);

        return View(course);
    }

    // =====================================================
    // EDIT (POST)
    // =====================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Edit(Course model)
    {
        ValidateCourse(model);

        if (model.CoreSpecializationId != null &&
            !_context.Specializations.Any(x => x.SpecializationId == model.CoreSpecializationId &&
                                               x.CourseId == model.CourseId))
        {
            ModelState.AddModelError(nameof(model.CoreSpecializationId),
                "That specialization does not belong to this course.");
        }

        if (!ModelState.IsValid)
        {
            LoadDropdowns(model.CourseId, model.CoreSubjectId);
            return View(model);
        }

        var existing = _context.Courses.Find(model.CourseId);

        if (existing == null)
            return NotFound();

        existing.CourseName = model.CourseName;
        existing.ShortName = model.ShortName;
        existing.CourseSlug = model.CourseSlug;
        existing.CourseFullName = model.CourseFullName;

        existing.LevelId = model.LevelId;
        existing.CategoryId = model.CategoryId;

        existing.DurationYears = model.DurationYears;
        existing.Description = model.Description;

        existing.DegreeTypeId = model.DegreeTypeId;
        existing.CoreSubjectId = model.CoreSubjectId;
        existing.CoreSpecializationId = model.CoreSpecializationId;

        // Preserve the course classification flags used by coaching/listing routes.
        existing.IsCoaching = model.IsCoaching;
        existing.IsCompetitiveExam = model.IsCompetitiveExam;
        existing.IsCertification = model.IsCertification;

        existing.IsActive = model.IsActive;

        if (string.IsNullOrWhiteSpace(existing.CourseSlug))
        {
            existing.CourseSlug = GenerateSlug(existing.CourseName);
        }

        _context.SaveChanges();

        TempData["Success"] = "Course updated successfully.";

        return RedirectToAction(nameof(Index));
    }

    // =====================================================
    // DELETE (SOFT DELETE)
    // =====================================================
    public IActionResult Delete(int id)
    {
        var course = _context.Courses.Find(id);

        if (course != null)
        {
            course.IsActive = false;
            _context.SaveChanges();

            TempData["Success"] = "Course deactivated successfully.";
        }

        return RedirectToAction(nameof(Index));
    }

    // =====================================================
    // DROPDOWNS
    // =====================================================
    // courseId: the course being edited (null on Create, so no specializations are listed).
    // selectedSubjectId: kept in the list even if inactive, so saving never blanks it.
    private void LoadDropdowns(int? courseId = null, int? selectedSubjectId = null)
    {
        ViewBag.Levels = _context.CourseLevels
            .Where(x => x.IsActive)
            .OrderBy(x => x.DisplayOrder)
            .ToList();

        ViewBag.Categories = _context.CourseCategories
            .Where(x => x.IsActive)
            .OrderBy(x => x.CategoryName)
            .ToList();

        ViewBag.DegreeTypes = _context.DegreeTypes
            .Where(x => x.IsActive)
            .OrderBy(x => x.DegreeName)
            .ToList();

        ViewBag.Subjects = _context.Subjects
            .Where(x => x.IsActive || x.SubjectId == selectedSubjectId)
            .OrderBy(x => x.SubjectName)
            .ToList();

        ViewBag.Specializations = _context.Specializations
            .AsNoTracking()
            .Where(x => x.CourseId == courseId)
            .OrderBy(x => x.SpecializationName)
            .ToList();
    }

    // Server-side checks shared by Create and Edit.
    private void ValidateCourse(Course model)
    {
        ValidateCategory(model);

        if (model.CategoryId > 0 &&
            !_context.CourseCategories.Any(x => x.CategoryId == model.CategoryId))
            ModelState.AddModelError(nameof(model.CategoryId), "Invalid category.");

        model.CourseName = model.CourseName?.Trim();
        if (string.IsNullOrEmpty(model.CourseName))
            ModelState.AddModelError(nameof(model.CourseName), "Course name is required.");

        if (!_context.CourseLevels.Any(x => x.LevelId == model.LevelId))
            ModelState.AddModelError(nameof(model.LevelId), "Select a course level.");

        if (model.CoreSubjectId != null &&
            !_context.Subjects.Any(x => x.SubjectId == model.CoreSubjectId))
            ModelState.AddModelError(nameof(model.CoreSubjectId), "Invalid subject.");

        // Keep a typed slug as it is, so existing public URLs do not change.
        model.CourseSlug = string.IsNullOrWhiteSpace(model.CourseSlug)
            ? GenerateSlug(model.CourseName)
            : model.CourseSlug.Trim();
        ModelState.Remove(nameof(model.CourseSlug));

        if (_context.Courses.Any(c => c.CourseSlug == model.CourseSlug && c.CourseId != model.CourseId))
            ModelState.AddModelError(nameof(model.CourseSlug), "Another course already uses this slug.");
    }

    // The category is required (category_id is NOT NULL). The form starts on a placeholder
    // so a wrong category is never picked by default; use "Other / Uncategorised" if none fit.
    private void ValidateCategory(Course model)
    {
        if (model.CategoryId <= 0)
        {
            ModelState.Remove(nameof(model.CategoryId));
            ModelState.AddModelError(nameof(model.CategoryId),
                "Select a course category. Choose 'Other / Uncategorised' if none of them fit.");
        }
    }

    // =====================================================
    // SLUG GENERATOR
    // =====================================================
    private string GenerateSlug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";

        return text
            .Trim()
            .ToLower()
            .Replace("&", "and")
            .Replace(".", "")
            .Replace(",", "")
            .Replace("/", "-")
            .Replace("(", "")
            .Replace(")", "")
            .Replace(" ", "-")
            .Replace("--", "-");
    }
}
}
