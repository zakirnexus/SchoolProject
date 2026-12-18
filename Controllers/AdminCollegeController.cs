using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;

using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Models.Colleges;
using SchoolProject.Models.Courses;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;


namespace SchoolProject.Controllers
{
    [Authorize(Roles = "Admin,Editor")]
    public class AdminCollegeController : Controller
    {
        private readonly AppDbContext _context;
        private const int BENGALURU_CITY_ID = 7281;

        public AdminCollegeController(AppDbContext context)
        {
            _context = context;
        }

        // ===== LIST ALL COLLEGES =====
        public IActionResult Index(string search = "", int? cityId = null)
        {
            var query = _context.Colleges
                .Include(c => c.City)
                .Include(c => c.CollegeCourses)
                .AsQueryable();

            if (!string.IsNullOrEmpty(search))
            {
                var searchLower = search.ToLower();
                query = query.Where(c =>
                    c.InstituteName.ToLower().Contains(searchLower) ||
                    (c.Keywords != null && c.Keywords.ToLower().Contains(searchLower)) ||
                    (c.Address != null && c.Address.ToLower().Contains(searchLower)) ||
                    (c.AboutInstitute != null && c.AboutInstitute.ToLower().Contains(searchLower)) ||
                    (c.City != null && c.City.CityName != null && c.City.CityName.ToLower().Contains(searchLower)));
            }

            if (cityId.HasValue)
                query = query.Where(c => c.CityId == cityId);

            var colleges = query
                .OrderByDescending(c => c.CreatedDate)
                .Take(500)
                .ToList();

            ViewBag.Cities = _context.Cities.Where(c => c.IsActive).ToList();
            return View(colleges);
        }


        // =====================================================
        // TENNIS COACHING INSTITUTES
        // Resolve the Tennis course by its stable slug, not numeric ID.
        // =====================================================

        private Course? GetTennisCoachingCourse()
        {
            return _context.Courses.FirstOrDefault(c =>
                c.CourseSlug != null &&
                c.CourseSlug.ToLower() == "tennis" &&
                c.IsActive &&
                c.IsCoaching);
        }

        [HttpGet]
        public IActionResult TennisCoaching()
        {
            var tennisCourse = GetTennisCoachingCourse();

            if (tennisCourse == null)
            {
                TempData["Error"] = "The active Tennis coaching course (slug: tennis) was not found. Check tb_courses.";
                return RedirectToAction(nameof(Index));
            }

            var institutes = _context.Colleges
                .AsNoTracking()
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CollegeCourses!.Any(cc =>
                    cc.CourseId == tennisCourse.CourseId && cc.IsActive))
                .OrderByDescending(c => c.IsActive)
                .ThenByDescending(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            ViewBag.TennisCourseName = tennisCourse.CourseName;
            return View(institutes);
        }

        [HttpGet]
        public IActionResult CreateTennisCoaching()
        {
            var tennisCourse = GetTennisCoachingCourse();

            if (tennisCourse == null)
            {
                TempData["Error"] = "The active Tennis coaching course (slug: tennis) was not found. Check tb_courses.";
                return RedirectToAction(nameof(TennisCoaching));
            }

            LoadCollegeDropdowns();

            var model = new College
            {
                CityId = BENGALURU_CITY_ID,
                IsActive = true,
                SportsFacilities = true,
                CreatedDate = DateTime.Now,
                Status = "Active"
            };

            ViewBag.TennisCourseName = tennisCourse.CourseName;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateTennisCoaching(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Academy name is required.");

            if (!model.CityId.HasValue)
                ModelState.AddModelError(nameof(College.CityId), "Please select a city.");

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "Academy picture");

            var tennisCourse = GetTennisCoachingCourse();
            if (tennisCourse == null)
                ModelState.AddModelError(string.Empty,
                    "The active Tennis coaching course was not found. No institute was saved.");

            if (!ModelState.IsValid)
            {
                LoadCollegeDropdowns();
                ViewBag.TennisCourseName = tennisCourse?.CourseName ?? "Tennis";
                return View(model);
            }

            var savedImagePaths = new List<string>();
            try
            {
                if (logoFile != null && logoFile.Length > 0)
                {
                    model.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    savedImagePaths.Add(model.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    model.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    savedImagePaths.Add(model.Photos);
                }

                var now = DateTime.Now;
                model.InstituteName = model.InstituteName!.Trim();
                model.InstituteSlug = $"temp-{Guid.NewGuid():N}";
                model.CreatedDate = now;
                model.ModifiedDate = now;
                model.Status ??= "Active";

                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    _context.Colleges.Add(model);
                    await _context.SaveChangesAsync();

                    model.InstituteSlug = GenerateUniqueInstituteSlug(
                        model.InstituteName, model.InstituteId);

                    var existingMapping = await _context.CollegeCourses
                        .FirstOrDefaultAsync(cc =>
                            cc.InstituteId == model.InstituteId &&
                            cc.CourseId == tennisCourse!.CourseId &&
                            cc.SpecializationId == null);

                    if (existingMapping == null)
                    {
                        _context.CollegeCourses.Add(new CollegeCourse
                        {
                            InstituteId = model.InstituteId,
                            CourseId = tennisCourse!.CourseId,
                            SpecializationId = null,
                            OriginalCourseName = "Tennis",
                            IsActive = true,
                            CreatedDate = now,
                            ModifiedDate = now
                        });
                    }
                    else
                    {
                        existingMapping.IsActive = true;
                        existingMapping.ModifiedDate = now;
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                DeleteSavedCollegeImages(savedImagePaths);
                throw;
            }

            TempData["Success"] = $"{model.InstituteName} was added and mapped to Tennis.";
            return RedirectToAction(nameof(TennisCoaching));
        }

        // =====================================================
        // TENNIS COACHING INSTITUTES
        // Resolve the Badminton course by its stable slug, not numeric ID.
        // =====================================================

        private Course? GetBadmintonCoachingCourse()
        {
            return _context.Courses.FirstOrDefault(c =>
                c.CourseSlug != null &&
                c.CourseSlug.ToLower() == "badminton" &&
                c.IsActive &&
                c.IsCoaching);
        }

        [HttpGet]
        public IActionResult BadmintonCoaching()
        {
            var badmintonCourse = GetBadmintonCoachingCourse();

            if (badmintonCourse == null)
            {
                TempData["Error"] = "The active Badminton coaching course (slug: badminton) was not found. Check tb_courses.";
                return RedirectToAction(nameof(Index));
            }

            var institutes = _context.Colleges
                .AsNoTracking()
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CollegeCourses!.Any(cc =>
                    cc.CourseId == badmintonCourse.CourseId && cc.IsActive))
                .OrderByDescending(c => c.IsActive)
                .ThenByDescending(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            ViewBag.BadmintonCourseName = badmintonCourse.CourseName;
            return View(institutes);
        }

        [HttpGet]
        public IActionResult CreateBadmintonCoaching()
        {
            var badmintonCourse = GetBadmintonCoachingCourse();

            if (badmintonCourse == null)
            {
                TempData["Error"] = "The active Badminton coaching course (slug: badminton) was not found. Check tb_courses.";
                return RedirectToAction(nameof(BadmintonCoaching));
            }

            LoadCollegeDropdowns();

            var model = new College
            {
                CityId = BENGALURU_CITY_ID,
                IsActive = true,
                SportsFacilities = true,
                CreatedDate = DateTime.Now,
                Status = "Active"
            };

            ViewBag.BadmintonCourseName = badmintonCourse.CourseName;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateBadmintonCoaching(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Academy name is required.");

            if (!model.CityId.HasValue)
                ModelState.AddModelError(nameof(College.CityId), "Please select a city.");

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "Academy picture");

            var badmintonCourse = GetBadmintonCoachingCourse();
            if (badmintonCourse == null)
                ModelState.AddModelError(string.Empty,
                    "The active Badminton coaching course was not found. No institute was saved.");

            if (!ModelState.IsValid)
            {
                LoadCollegeDropdowns();
                ViewBag.BadmintonCourseName = badmintonCourse?.CourseName ?? "Badminton";
                return View(model);
            }

            var savedImagePaths = new List<string>();
            try
            {
                if (logoFile != null && logoFile.Length > 0)
                {
                    model.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    savedImagePaths.Add(model.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    model.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    savedImagePaths.Add(model.Photos);
                }

                var now = DateTime.Now;
                model.InstituteName = model.InstituteName!.Trim();
                model.InstituteSlug = $"temp-{Guid.NewGuid():N}";
                model.CreatedDate = now;
                model.ModifiedDate = now;
                model.Status ??= "Active";

                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    _context.Colleges.Add(model);
                    await _context.SaveChangesAsync();

                    model.InstituteSlug = GenerateUniqueInstituteSlug(
                        model.InstituteName, model.InstituteId);

                    var existingMapping = await _context.CollegeCourses
                        .FirstOrDefaultAsync(cc =>
                            cc.InstituteId == model.InstituteId &&
                            cc.CourseId == badmintonCourse!.CourseId &&
                            cc.SpecializationId == null);

                    if (existingMapping == null)
                    {
                        _context.CollegeCourses.Add(new CollegeCourse
                        {
                            InstituteId = model.InstituteId,
                            CourseId = badmintonCourse!.CourseId,
                            SpecializationId = null,
                            OriginalCourseName = "Badminton",
                            IsActive = true,
                            CreatedDate = now,
                            ModifiedDate = now
                        });
                    }
                    else
                    {
                        existingMapping.IsActive = true;
                        existingMapping.ModifiedDate = now;
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                DeleteSavedCollegeImages(savedImagePaths);
                throw;
            }

            TempData["Success"] = $"{model.InstituteName} was added and mapped to Badminton.";
            return RedirectToAction(nameof(BadmintonCoaching));
        }


        // =====================================================
        // TENNIS COACHING INSTITUTES
        // Resolve the Mountaineering course by its stable slug, not numeric ID.
        // =====================================================

        private Course? GetMountaineeringCoachingCourse()
        {
            return _context.Courses.FirstOrDefault(c =>
                c.CourseSlug != null &&
                c.CourseSlug.ToLower() == "mountaineering" &&
                c.IsActive &&
                c.IsCoaching);
        }

        [HttpGet]
        public IActionResult MountaineeringCoaching()
        {
            var mountaineeringCourse = GetMountaineeringCoachingCourse();

            if (mountaineeringCourse == null)
            {
                TempData["Error"] = "The active Mountaineering coaching course (slug: mountaineering) was not found. Check tb_courses.";
                return RedirectToAction(nameof(Index));
            }

            var institutes = _context.Colleges
                .AsNoTracking()
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CollegeCourses!.Any(cc =>
                    cc.CourseId == mountaineeringCourse.CourseId && cc.IsActive))
                .OrderByDescending(c => c.IsActive)
                .ThenByDescending(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            ViewBag.MountaineeringCourseName = mountaineeringCourse.CourseName;
            return View(institutes);
        }

        [HttpGet]
        public IActionResult CreateMountaineeringCoaching()
        {
            var mountaineeringCourse = GetMountaineeringCoachingCourse();

            if (mountaineeringCourse == null)
            {
                TempData["Error"] = "The active Mountaineering coaching course (slug: mountaineering) was not found. Check tb_courses.";
                return RedirectToAction(nameof(MountaineeringCoaching));
            }

            LoadCollegeDropdowns();

            var model = new College
            {
                CityId = BENGALURU_CITY_ID,
                IsActive = true,
                SportsFacilities = true,
                CreatedDate = DateTime.Now,
                Status = "Active"
            };

            ViewBag.MountaineeringCourseName = mountaineeringCourse.CourseName;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateMountaineeringCoaching(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Academy name is required.");

            if (!model.CityId.HasValue)
                ModelState.AddModelError(nameof(College.CityId), "Please select a city.");

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "Academy picture");

            var mountaineeringCourse = GetMountaineeringCoachingCourse();
            if (mountaineeringCourse == null)
                ModelState.AddModelError(string.Empty,
                    "The active Mountaineering coaching course was not found. No institute was saved.");

            if (!ModelState.IsValid)
            {
                LoadCollegeDropdowns();
                ViewBag.MountaineeringCourseName = mountaineeringCourse?.CourseName ?? "Mountaineering";
                return View(model);
            }

            var savedImagePaths = new List<string>();
            try
            {
                if (logoFile != null && logoFile.Length > 0)
                {
                    model.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    savedImagePaths.Add(model.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    model.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    savedImagePaths.Add(model.Photos);
                }

                var now = DateTime.Now;
                model.InstituteName = model.InstituteName!.Trim();
                model.InstituteSlug = $"temp-{Guid.NewGuid():N}";
                model.CreatedDate = now;
                model.ModifiedDate = now;
                model.Status ??= "Active";

                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    _context.Colleges.Add(model);
                    await _context.SaveChangesAsync();

                    model.InstituteSlug = GenerateUniqueInstituteSlug(
                        model.InstituteName, model.InstituteId);

                    var existingMapping = await _context.CollegeCourses
                        .FirstOrDefaultAsync(cc =>
                            cc.InstituteId == model.InstituteId &&
                            cc.CourseId == mountaineeringCourse!.CourseId &&
                            cc.SpecializationId == null);

                    if (existingMapping == null)
                    {
                        _context.CollegeCourses.Add(new CollegeCourse
                        {
                            InstituteId = model.InstituteId,
                            CourseId = mountaineeringCourse!.CourseId,
                            SpecializationId = null,
                            OriginalCourseName = "Mountaineering",
                            IsActive = true,
                            CreatedDate = now,
                            ModifiedDate = now
                        });
                    }
                    else
                    {
                        existingMapping.IsActive = true;
                        existingMapping.ModifiedDate = now;
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                DeleteSavedCollegeImages(savedImagePaths);
                throw;
            }

            TempData["Success"] = $"{model.InstituteName} was added and mapped to Mountaineering.";
            return RedirectToAction(nameof(MountaineeringCoaching));
        }


        // =====================================================
        // SWIMMING COACHING SCHOOLS
        // Resolve the active course by slug; do not hardcode its ID.
        // =====================================================

        [HttpGet]
        public IActionResult SwimmingCoaching()
        {
            var swimmingCourse = GetSwimmingClassesCourse();

            if (swimmingCourse == null)
            {
                TempData["Error"] =
                    "The active Swimming Classes coaching course was not found. Check tb_courses.";
                return RedirectToAction(nameof(Index));
            }

            var institutes = _context.Colleges
                .AsNoTracking()
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CollegeCourses!.Any(cc =>
                    cc.CourseId == swimmingCourse.CourseId && cc.IsActive))
                .OrderByDescending(c => c.IsActive)
                .ThenByDescending(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            ViewBag.SwimmingCourseName = swimmingCourse.CourseName;
            return View(institutes);
        }

        [HttpGet]
        public IActionResult CreateSwimmingCoaching()
        {
            var swimmingCourse = GetSwimmingClassesCourse();

            if (swimmingCourse == null)
            {
                TempData["Error"] =
                    "The active Swimming Classes coaching course was not found. Check tb_courses.";
                return RedirectToAction(nameof(SwimmingCoaching));
            }

            LoadCollegeDropdowns();

            var model = new College
            {
                CityId = BENGALURU_CITY_ID,
                IsActive = true,
                SportsFacilities = true,
                CreatedDate = DateTime.Now
            };

            ViewBag.SwimmingCourseName = swimmingCourse.CourseName;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateSwimmingCoaching(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Academy name is required.");

            if (!model.CityId.HasValue)
                ModelState.AddModelError(nameof(College.CityId), "Please select a city.");

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "College picture");

            var swimmingCourse = GetSwimmingClassesCourse();
            if (swimmingCourse == null)
            {
                ModelState.AddModelError(string.Empty,
                    "The active Swimming Classes coaching course was not found. No institute was saved.");
            }

            if (!ModelState.IsValid)
            {
                LoadCollegeDropdowns();
                ViewBag.SwimmingCourseName = swimmingCourse?.CourseName ?? "Swimming Classes";
                return View(model);
            }

            var savedImagePaths = new List<string>();
            try
            {
                // Images are saved under wwwroot so they are served as normal static files.
                if (logoFile != null && logoFile.Length > 0)
                {
                    model.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    savedImagePaths.Add(model.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    model.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    savedImagePaths.Add(model.Photos);
                }

                var now = DateTime.Now;
                model.InstituteName = model.InstituteName!.Trim();
                // A temporary unique slug avoids a collision before the identity ID is known.
                model.InstituteSlug = $"temp-{Guid.NewGuid():N}";
                model.CreatedDate = now;
                model.ModifiedDate = now;

                // The institute and Swimming Classes mapping are committed together.
                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    _context.Colleges.Add(model);
                    await _context.SaveChangesAsync(); // Generates InstituteId.

                    // Create a readable slug without the database institute ID.
                    // A small numeric suffix is used only when another institute
                    // already has the exact same slug.
                    model.InstituteSlug = GenerateUniqueInstituteSlug(
                        model.InstituteName, model.InstituteId);

                    _context.CollegeCourses.Add(new CollegeCourse
                    {
                        InstituteId = model.InstituteId,
                        CourseId = swimmingCourse!.CourseId,
                        SpecializationId = null,
                        IsActive = true,
                        CreatedDate = now,
                        ModifiedDate = now
                    });

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                // Avoid leaving orphaned uploads when the database save fails.
                DeleteSavedCollegeImages(savedImagePaths);
                throw;
            }

            TempData["Success"] =
                $"{model.InstituteName} was added and mapped to Swimming Classes.";

            return RedirectToAction(nameof(SwimmingCoaching));
        }


        // =====================================================
        // MICROLIGHT FLYING INSTITUTES
        // Resolve the coaching course by its stable slug, not numeric ID.
        // =====================================================

        private Course? GetMicrolightFlyingCourse()
        {
            return _context.Courses.FirstOrDefault(c =>
                c.CourseSlug != null &&
                c.CourseSlug.ToLower() == "microlight-flying" &&
                c.IsActive &&
                c.IsCoaching);
        }

        [HttpGet]
        public IActionResult MicrolightFlyingCoaching()
        {
            var course = GetMicrolightFlyingCourse();

            if (course == null)
            {
                TempData["Error"] = "The active Microlight Flying coaching course (slug: microlight-flying) was not found. Check tb_courses.";
                return RedirectToAction(nameof(Index));
            }

            var institutes = _context.Colleges
                .AsNoTracking()
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CollegeCourses!.Any(cc =>
                    cc.CourseId == course.CourseId && cc.IsActive))
                .OrderByDescending(c => c.IsActive)
                .ThenByDescending(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            ViewBag.MicrolightFlyingCourseName = course.CourseName;
            return View(institutes);
        }

        [HttpGet]
        public IActionResult CreateMicrolightFlyingCoaching()
        {
            var course = GetMicrolightFlyingCourse();

            if (course == null)
            {
                TempData["Error"] = "The active Microlight Flying coaching course (slug: microlight-flying) was not found. Check tb_courses.";
                return RedirectToAction(nameof(MicrolightFlyingCoaching));
            }

            LoadCollegeDropdowns();

            var model = new College
            {
                CityId = BENGALURU_CITY_ID,
                IsActive = true,
                SportsFacilities = true,
                CreatedDate = DateTime.Now,
                Status = "Active"
            };

            ViewBag.MicrolightFlyingCourseName = course.CourseName;
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> CreateMicrolightFlyingCoaching(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Institute name is required.");

            if (!model.CityId.HasValue)
                ModelState.AddModelError(nameof(College.CityId), "Please select a city.");

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "Institute picture");

            var course = GetMicrolightFlyingCourse();
            if (course == null)
                ModelState.AddModelError(string.Empty,
                    "The active Microlight Flying coaching course was not found. No institute was saved.");

            if (!ModelState.IsValid)
            {
                LoadCollegeDropdowns();
                ViewBag.MicrolightFlyingCourseName = course?.CourseName ?? "Microlight Flying";
                return View(model);
            }

            var savedImagePaths = new List<string>();
            try
            {
                if (logoFile != null && logoFile.Length > 0)
                {
                    model.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    savedImagePaths.Add(model.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    model.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    savedImagePaths.Add(model.Photos);
                }

                var now = DateTime.Now;
                model.InstituteName = model.InstituteName!.Trim();
                model.InstituteSlug = $"temp-{Guid.NewGuid():N}";
                model.CreatedDate = now;
                model.ModifiedDate = now;
                model.Status ??= "Active";

                await using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    _context.Colleges.Add(model);
                    await _context.SaveChangesAsync();

                    model.InstituteSlug = GenerateUniqueInstituteSlug(
                        model.InstituteName, model.InstituteId);

                    var existingMapping = await _context.CollegeCourses
                        .FirstOrDefaultAsync(cc =>
                            cc.InstituteId == model.InstituteId &&
                            cc.CourseId == course!.CourseId &&
                            cc.SpecializationId == null);

                    if (existingMapping == null)
                    {
                        _context.CollegeCourses.Add(new CollegeCourse
                        {
                            InstituteId = model.InstituteId,
                            CourseId = course!.CourseId,
                            SpecializationId = null,
                            OriginalCourseName = course.CourseName,
                            IsActive = true,
                            CreatedDate = now,
                            ModifiedDate = now
                        });
                    }
                    else
                    {
                        existingMapping.IsActive = true;
                        existingMapping.ModifiedDate = now;
                    }

                    await _context.SaveChangesAsync();
                    await transaction.CommitAsync();
                }
                catch
                {
                    await transaction.RollbackAsync();
                    throw;
                }
            }
            catch
            {
                DeleteSavedCollegeImages(savedImagePaths);
                throw;
            }

            TempData["Success"] =
                $"{model.InstituteName} was added and mapped to Microlight Flying.";

            return RedirectToAction(nameof(MicrolightFlyingCoaching));
        }

        // ===== CREATE (GET) =====
        public IActionResult Create()
        {
            var model = new College
            {
                CityId = BENGALURU_CITY_ID,  // Bengaluru pre-selected
                IsActive = true,
                CreatedDate = DateTime.Now
            };
            ViewBag.Cities = _context.Cities.Where(c => c.IsActive).ToList();
            ViewBag.States = _context.States.Where(s => s.IsActive).ToList();
            ViewBag.Localities = _context.Localities.Where(l => l.IsActive).ToList();
            ViewBag.Coeds = _context.Coeds.ToList();
            ViewBag.Ownerships = _context.InstOwnerships.ToList();
            return View();
        }

        // ===== CREATE (POST) =====
        [HttpPost]
        public IActionResult Create(College model)
        {
            if (!ModelState.IsValid)
            {
                ViewBag.Cities = _context.Cities.Where(c => c.IsActive).ToList();
                return View(model);
            }

            model.InstituteSlug = GenerateUniqueInstituteSlug(model.InstituteName);
            model.CreatedDate = DateTime.Now;
            model.ModifiedDate = DateTime.Now;

            _context.Colleges.Add(model);
            _context.SaveChanges();

            return RedirectToAction("Index");
        }

        // ===== EDIT (GET) =====
        public IActionResult Edit(int id)
        {
            var college = _context.Colleges.Find(id);
            if (college == null) return NotFound();
            
            ViewBag.Cities = _context.Cities.Where(c => c.IsActive).ToList();
            ViewBag.States = _context.States.Where(s => s.IsActive).ToList();
            ViewBag.Localities = _context.Localities.Where(l => l.IsActive).ToList();
            ViewBag.Coeds = _context.Coeds.ToList();
            ViewBag.Ownerships = _context.InstOwnerships.ToList();

            return View(college);
        }

        // ===== EDIT (POST) =====
        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> Edit(
            College model, IFormFile? logoFile, IFormFile? collegePhotoFile)
        {
            var existing = await _context.Colleges
                .FirstOrDefaultAsync(c => c.InstituteId == model.InstituteId);

            if (existing == null)
                return NotFound();

            AddImageValidationError(logoFile, "Logo");
            AddImageValidationError(collegePhotoFile, "College picture");

            if (string.IsNullOrWhiteSpace(model.InstituteName))
                ModelState.AddModelError(nameof(College.InstituteName), "Institute name is required.");

            if (!ModelState.IsValid)
            {
                // Keep the currently saved images visible if the form needs correction.
                model.Logo = existing.Logo;
                model.Photos = existing.Photos;
                LoadCollegeDropdowns();
                return View(model);
            }

            var newlySavedImages = new List<string>();

            try
            {
                // Upload only when a new file is selected. Otherwise retain the existing path.
                if (logoFile != null && logoFile.Length > 0)
                {
                    existing.Logo = await SaveCollegeImageAsync(logoFile, "logos");
                    newlySavedImages.Add(existing.Logo);
                }

                if (collegePhotoFile != null && collegePhotoFile.Length > 0)
                {
                    existing.Photos = await SaveCollegeImageAsync(collegePhotoFile, "photos");
                    newlySavedImages.Add(existing.Photos);
                }

                existing.InstituteName = model.InstituteName!.Trim();
                existing.Address = model.Address;
                existing.LocalityId = model.LocalityId;
                existing.CityId = model.CityId;
                existing.StateId = model.StateId;
                existing.Pincode = model.Pincode;
                existing.Telephone = model.Telephone;
                existing.Mobile = model.Mobile;
                existing.Email = model.Email;
                existing.Email2 = model.Email2;
                existing.Website = model.Website;
                existing.Estd = model.Estd;
                existing.Accreditation = model.Accreditation;
                existing.NaacGrade = model.NaacGrade;
                existing.NbaAccredited = model.NbaAccredited;
                existing.ApprovedBy = model.ApprovedBy;
                existing.AffiliatedTo = model.AffiliatedTo;
                existing.CoedId = model.CoedId;
                existing.InstOwnershipId = model.InstOwnershipId;
                existing.HostelAvailable = model.HostelAvailable;
                existing.TransportAvailable = model.TransportAvailable;
                existing.LibraryAvailable = model.LibraryAvailable;
                existing.SportsFacilities = model.SportsFacilities;
                existing.WifiCampus = model.WifiCampus;
                existing.PlacementPercentage = model.PlacementPercentage;
                existing.AvgPackageLpa = model.AvgPackageLpa;
                existing.TopRecruiters = model.TopRecruiters;
                existing.ScholarshipAvailable = model.ScholarshipAvailable;
                existing.ScholarshipDetails = model.ScholarshipDetails;
                existing.MetaTitle = model.MetaTitle;
                existing.MetaDescription = model.MetaDescription;
                existing.Keywords = model.Keywords;
                existing.AboutInstitute = model.AboutInstitute;
                existing.ListingRank = model.ListingRank;
                existing.IsSponsored = model.IsSponsored;
                existing.IsFeatured = model.IsFeatured;
                existing.IsActive = model.IsActive;
                existing.ModifiedDate = DateTime.Now;

                // Clean legacy slugs ending in the database ID when an institute is edited.
                // Keep already-clean, established slugs stable to avoid unnecessary URL changes.
                var hasLegacyIdSuffix = !string.IsNullOrWhiteSpace(existing.InstituteSlug) &&
                    existing.InstituteSlug.EndsWith(
                        $"-{existing.InstituteId}", StringComparison.OrdinalIgnoreCase);

                if (hasLegacyIdSuffix || string.IsNullOrWhiteSpace(existing.InstituteSlug))
                {
                    existing.InstituteSlug = GenerateUniqueInstituteSlug(
                        existing.InstituteName, existing.InstituteId);
                }

                await _context.SaveChangesAsync();
            }
            catch
            {
                // Remove newly uploaded files if the database update fails.
                DeleteSavedCollegeImages(newlySavedImages);
                throw;
            }

            TempData["Success"] = "Institute details and images updated successfully.";
            return RedirectToAction("Edit", new { id = existing.InstituteId });
        }

        // ===== DELETE =====
        public IActionResult Delete(int id)
        {
            var college = _context.Colleges.Find(id);
            if (college != null)
            {
                // Soft delete
                college.IsActive = false;
                college.ModifiedDate = DateTime.Now;
                _context.SaveChanges();
            }
            return RedirectToAction("Index");
        }

        // ===== MANAGE COURSES FOR A COLLEGE =====
        public IActionResult Courses(int collegeId)
        {
            var college = _context.Colleges
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.Course)
                .FirstOrDefault(c => c.InstituteId == collegeId);

            if (college == null) return NotFound();

            ViewBag.AllCourses = _context.Courses
                .Where(c => c.IsActive)
                .OrderBy(c => c.CourseName)
                .ToList();

            // NEW: Load all specializations grouped by course for dropdown
            ViewBag.Specializations = _context.Specializations
                .Where(s => s.IsActive)
                .OrderBy(s => s.CourseId)
                .ThenBy(s => s.SpecializationName)
                .ToList();

            return View(college);
        }

        [HttpPost]
        public IActionResult AddCourse(int instituteId, int courseId, int? specializationId,
        string? feesStructure, string? entranceExam, string? courseDuration, int? totalSeats = null)
        {
            var old = _context.CollegeCourses.FirstOrDefault(x =>
                x.InstituteId == instituteId && x.CourseId == courseId &&
                x.SpecializationId == specializationId);
            if (old != null)
            {
                old.IsActive = true;
                old.FeesStructure = feesStructure ?? old.FeesStructure;
                old.EntranceExam = entranceExam ?? old.EntranceExam;
                old.CourseDuration = courseDuration ?? old.CourseDuration;
                old.TotalSeats = totalSeats ?? old.TotalSeats;
                old.ModifiedDate = DateTime.Now;
                _context.SaveChanges();

                TempData["Success"] = "Course saved.";
                return RedirectToAction("Courses", new { collegeId = instituteId });
            }

            var cc = new CollegeCourse
            {
                InstituteId = instituteId,
                CourseId = courseId,
                SpecializationId = specializationId,  // Store ID instead of text
                FeesStructure = feesStructure,
                EntranceExam = entranceExam,
                CourseDuration = courseDuration,
                TotalSeats = totalSeats,
                IsActive = true,
                CreatedDate = DateTime.Now
            };

            _context.CollegeCourses.Add(cc);
            _context.SaveChanges();

            TempData["Success"] = "Course added successfully.";
            return RedirectToAction("Courses", new { collegeId = instituteId });
        }

        [HttpPost]
public IActionResult RemoveCourse(int collegeCourseId)
{
    var cc = _context.CollegeCourses.Find(collegeCourseId);
    if (cc != null)
    {
        cc.IsActive = false;
        cc.ModifiedDate = DateTime.Now;
        _context.SaveChanges();
        
        TempData["Success"] = "Course removed successfully.";
        return RedirectToAction("Courses", new { collegeId = cc.InstituteId });
    }
    
    TempData["Error"] = "Course not found.";
    return RedirectToAction("Index");
}

        [HttpGet]
        public IActionResult EditCourse(int id)
        {
            var cc = _context.CollegeCourses
                .Include(x => x.College)
                .Include(x => x.Course)
                .FirstOrDefault(x => x.CollegeCourseId == id);
            if (cc == null) return NotFound();

            ViewBag.Specializations = _context.Specializations
                .Where(s => s.CourseId == cc.CourseId &&
                            (s.IsActive || s.SpecializationId == cc.SpecializationId))
                .OrderBy(s => s.SpecializationName)
                .ToList();

            return View(cc);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult EditCourse(int collegeCourseId, int? specializationId,
            string? feesStructure, string? entranceExam, string? courseDuration, int? totalSeats)
        {
            var cc = _context.CollegeCourses.Find(collegeCourseId);
            if (cc == null) return NotFound();

            bool duplicate = _context.CollegeCourses.Any(x =>
                x.CollegeCourseId != collegeCourseId &&
                x.InstituteId == cc.InstituteId && x.CourseId == cc.CourseId &&
                x.SpecializationId == specializationId);
            if (duplicate)
            {
                TempData["EditError"] =
                    "This college already has that course and specialization (it may be a removed entry). " +
                    "Use Add Course to restore it.";
                return RedirectToAction(nameof(EditCourse), new { id = collegeCourseId });
            }

            cc.SpecializationId = specializationId;
            cc.FeesStructure = feesStructure;
            cc.EntranceExam = entranceExam;
            cc.CourseDuration = courseDuration;
            cc.TotalSeats = totalSeats;
            cc.ModifiedDate = DateTime.Now;
            _context.SaveChanges();

            TempData["Success"] = "Course updated.";
            return RedirectToAction("Courses", new { collegeId = cc.InstituteId });
        }

        // ===== ENQUIRIES =====
        public IActionResult Enquiries(string college = "", string fromDate = "", string toDate = "")
        {
            var query = _context.CollegeEnquiries
                .Include(e => e.College)
                .AsQueryable();

            if (!string.IsNullOrEmpty(college))
                query = query.Where(e => e.College!.InstituteName.Contains(college));

            if (!string.IsNullOrEmpty(fromDate) && DateTime.TryParse(fromDate, out var from))
                query = query.Where(e => e.EntryDate >= from);

            if (!string.IsNullOrEmpty(toDate) && DateTime.TryParse(toDate, out var to))
                query = query.Where(e => e.EntryDate <= to);

            var enquiries = query
                .OrderByDescending(e => e.EntryDate)
                .Take(500)
                .ToList();

            return View(enquiries);
        }

        // ===== ADMIN FORM DROPDOWNS =====
        private void LoadCollegeDropdowns()
        {
            ViewBag.Cities = _context.Cities
                .Where(c => c.IsActive)
                .OrderBy(c => c.CityName)
                .ToList();

            ViewBag.States = _context.States
                .Where(s => s.IsActive)
                .OrderBy(s => s.StateName)
                .ToList();

            ViewBag.Localities = _context.Localities
                .Where(l => l.IsActive)
                .OrderBy(l => l.LocalityName)
                .ToList();

            ViewBag.Coeds = _context.Coeds.ToList();
            ViewBag.Ownerships = _context.InstOwnerships.ToList();
        }

        // Resolve by stable course slug, never by a hardcoded numeric course ID.
        private SchoolProject.Models.Courses.Course? GetSwimmingClassesCourse()
        {
            return _context.Courses.FirstOrDefault(c =>
                c.CourseSlug != null &&
                c.CourseSlug.ToLower() == "swimming-classes" &&
                c.IsActive &&
                c.IsCoaching);
        }

        // ===== SWIMMING ACADEMY IMAGE UPLOADS =====
        private void AddImageValidationError(IFormFile? file, string label)
        {
            if (file == null || file.Length == 0)
                return;

            const long maxBytes = 5 * 1024 * 1024;
            if (file.Length > maxBytes)
            {
                ModelState.AddModelError(string.Empty, $"{label} must be 5 MB or smaller.");
                return;
            }

            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp"))
            {
                ModelState.AddModelError(string.Empty,
                    $"{label} must be a JPG, JPEG, PNG or WEBP image.");
                return;
            }

            Span<byte> header = stackalloc byte[12];
            using var stream = file.OpenReadStream();
            var bytesRead = stream.Read(header);

            var isJpeg = (extension == ".jpg" || extension == ".jpeg") &&
                         bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
            var isPng = extension == ".png" && bytesRead >= 8 &&
                        header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                        header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;
            var isWebp = extension == ".webp" && bytesRead >= 12 &&
                         header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
                         header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P';

            if (!isJpeg && !isPng && !isWebp)
                ModelState.AddModelError(string.Empty, $"The selected {label.ToLowerInvariant()} is not a valid image file.");
        }

        private static async Task<string> SaveCollegeImageAsync(IFormFile file, string imageType)
        {
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            var fileName = $"{Guid.NewGuid():N}{extension}";
            var relativePath = $"/uploads/colleges/{imageType}/{fileName}";
            var uploadDirectory = Path.Combine(
                Directory.GetCurrentDirectory(), "wwwroot", "uploads", "colleges", imageType);

            Directory.CreateDirectory(uploadDirectory);
            var physicalPath = Path.Combine(uploadDirectory, fileName);

            await using var output = new FileStream(
                physicalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 81920, useAsync: true);
            await file.CopyToAsync(output);

            return relativePath;
        }

        private static void DeleteSavedCollegeImages(IEnumerable<string> imagePaths)
        {
            foreach (var imagePath in imagePaths)
            {
                try
                {
                    var relative = imagePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    var physicalPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relative);
                    if (System.IO.File.Exists(physicalPath))
                        System.IO.File.Delete(physicalPath);
                }
                catch
                {
                    // Cleanup failure must not hide the original save exception.
                }
            }
        }

        // ===== SLUG GENERATORS =====
        private string GenerateUniqueInstituteSlug(string? title, int? excludeInstituteId = null)
        {
            var baseSlug = GenerateSlug(title);
            if (string.IsNullOrWhiteSpace(baseSlug))
                baseSlug = "institute";

            var candidate = baseSlug;
            var suffix = 2;

            while (_context.Colleges.AsNoTracking().Any(c =>
                c.InstituteSlug != null &&
                c.InstituteSlug.ToLower() == candidate.ToLower() &&
                (!excludeInstituteId.HasValue || c.InstituteId != excludeInstituteId.Value)))
            {
                // The suffix resolves a genuine duplicate; it is NOT the institute ID.
                candidate = $"{baseSlug}-{suffix}";
                suffix++;
            }

            return candidate;
        }

        private string GenerateSlug(string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return "";

            return title.Trim().ToLowerInvariant()
                .Replace("&", "and")
                .Replace(" ", "-")
                .Replace(",", "")
                .Replace(".", "")
                .Replace("/", "-")
                .Replace("\\", "-")
                .Replace("(", "")
                .Replace(")", "")
                .Replace("--", "-")
                .Trim('-');
        }
    }
}
