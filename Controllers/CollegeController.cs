using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using Ganss.Xss;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SchoolProject.Data;
using SchoolProject.Models;
using SchoolProject.Models.Colleges;
using SchoolProject.Models.Courses;
using SchoolProject.Services;
using SchoolProject.Services.Education;
using SchoolProject.Services.Education.Resolvers;

namespace SchoolProject.Controllers
{
    public class CollegeEnquiryDto
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Message { get; set; }
        public int InstituteId { get; set; }
        public int? CourseId { get; set; }
        public string? College { get; set; }
        public string? PageUrl { get; set; }
        public string? QueryType { get; set; }
        public string? Honeypot { get; set; }
        public string? RecaptchaToken { get; set; }
    }

    public class CollegeController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IListingService _listingService;
        private readonly ICityResolver _cityResolver;
        private readonly ContentService _contentService;
        private readonly EmailService _emailService;
        private readonly ReCaptchaService _recaptchaService;
        private readonly IMemoryCache _cache;
        private readonly IListingCourseResolver _listingCourseResolver;
        private readonly IDisplayNameService _displayNameService;

        public CollegeController(
            AppDbContext context,
            ContentService contentService,
            EmailService emailService,
            ReCaptchaService recaptchaService,
            IMemoryCache cache,
            IListingService listingService,
            ICityResolver cityResolver,
            IListingCourseResolver listingCourseResolver,
            IDisplayNameService displayNameService)
        {
            _context = context;
            _contentService = contentService;
            _emailService = emailService;
            _recaptchaService = recaptchaService;
            _cache = cache;
            _listingService = listingService;
            _cityResolver = cityResolver;
            _listingCourseResolver = listingCourseResolver;
            _displayNameService = displayNameService;
        }


        // ===== COLLEGE DIRECTORY: /colleges/ =====
        [HttpGet("/colleges")]
        public async Task<IActionResult> Directory(string? q = null, int? localityId = null, int page = 1)
        {
            const int pageSize = 12;
            page = Math.Max(1, page);

            var city = await _context.Cities.AsNoTracking()
                .FirstOrDefaultAsync(c => c.CitySlug == "bangalore");

            if (city == null)
                city = await _context.Cities.AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CityName == "Bengaluru");

            if (city == null)
                return NotFound("Bangalore city record was not found.");

            // Keep the base query free of Includes. Search, count and paging should
            // operate on the Colleges table and correlated EXISTS checks only.
            var baseQuery = _context.Colleges.AsNoTracking()
                .Where(c => c.IsActive && c.CityId == city.CityId);

            var term = q?.Trim() ?? string.Empty;
            var acronymMatchIds = new List<int>();

            if (!string.IsNullOrWhiteSpace(term))
            {
                var acronymTerm = new string(term.Where(char.IsLetterOrDigit).ToArray())
                    .ToUpperInvariant();

                // Acronym resolution is needed for searches such as JNC.
                // Do not load names for ordinary word searches such as "jyot".
                if (acronymTerm.Length >= 2 && acronymTerm.Length <= 8 &&
                    acronymTerm.All(char.IsLetter) &&
                    acronymTerm == term.Replace(" ", string.Empty).ToUpperInvariant())
                {
                    var names = await _context.Colleges.AsNoTracking()
                        .Where(c => c.IsActive && c.CityId == city.CityId && c.InstituteName != null)
                        .Select(c => new { c.InstituteId, c.InstituteName })
                        .ToListAsync();

                    acronymMatchIds = names
                        .Where(c =>
                        {
                            var initials = string.Concat((c.InstituteName ?? string.Empty)
                                .Split(new[] { ' ', '-', '/', '&', ',', '.', '(', ')' },
                                    StringSplitOptions.RemoveEmptyEntries)
                                .Select(word => char.ToUpperInvariant(word[0])));
                            return initials == acronymTerm;
                        })
                        .Select(c => c.InstituteId)
                        .ToList();
                }

                baseQuery = baseQuery.Where(c =>
                    (c.InstituteName != null && c.InstituteName.Contains(term)) ||
                    (c.Address != null && c.Address.Contains(term)) ||
                    (c.Locality != null && c.Locality.LocalityName != null &&
                        c.Locality.LocalityName.Contains(term)) ||
                    c.CollegeCourses!.Any(cc => cc.IsActive && cc.Course != null &&
                        cc.Course.CourseName != null && cc.Course.CourseName.Contains(term)) ||
                    (acronymMatchIds.Count > 0 && acronymMatchIds.Contains(c.InstituteId)));
            }

            if (localityId.HasValue && localityId.Value > 0)
                baseQuery = baseQuery.Where(c => c.LocalityId == localityId.Value);

            // Materialize only the lightweight matching college fields. This lets us
            // remove duplicate database records BEFORE pagination, so duplicates do
            // not occupy multiple cards or distort the page count.
            var candidates = await baseQuery
                .Select(c => new
                {
                    c.InstituteId,
                    c.InstituteName,
                    c.Address,
                    c.LocalityId,
                    c.IsSponsored,
                    c.ListingRank
                })
                .ToListAsync();

            string NormalizeKey(string? value) =>
                string.Join(" ", (value ?? string.Empty).Trim().ToLowerInvariant()
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

            // Same college name + locality + address is treated as a duplicate.
            // Different branches/locations remain separate listings.
            var uniqueCandidates = candidates
                .GroupBy(c => string.Join("|",
                    NormalizeKey(c.InstituteName),
                    c.LocalityId?.ToString() ?? string.Empty,
                    NormalizeKey(c.Address)))
                .Select(g => g
                    .OrderByDescending(c => c.IsSponsored)
                    .ThenBy(c => c.ListingRank == null || c.ListingRank == 0 ? 1 : 0)
                    .ThenBy(c => c.ListingRank)
                    .ThenBy(c => c.InstituteId)
                    .First())
                .ToList();

            var orderedCandidates = uniqueCandidates
                .OrderBy(c => string.IsNullOrWhiteSpace(term) ? 0 :
                    string.Equals(c.InstituteName, term, StringComparison.OrdinalIgnoreCase) ? 0 :
                    (c.InstituteName != null && c.InstituteName.StartsWith(term, StringComparison.OrdinalIgnoreCase)) ? 1 :
                    (c.InstituteName != null && c.InstituteName.Contains(term, StringComparison.OrdinalIgnoreCase)) ? 2 :
                    acronymMatchIds.Contains(c.InstituteId) ? 3 :
                    (c.Address != null && c.Address.Contains(term, StringComparison.OrdinalIgnoreCase)) ? 5 : 6)
                .ThenByDescending(c => c.IsSponsored)
                .ThenBy(c => c.ListingRank == null || c.ListingRank == 0 ? 1 : 0)
                .ThenBy(c => c.ListingRank)
                .ThenBy(c => c.InstituteName)
                .ToList();

            var totalColleges = orderedCandidates.Count;
            var pageIds = orderedCandidates
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => c.InstituteId)
                .ToList();

            // Load navigation data only for the 12 selected colleges.
            var colleges = await _context.Colleges.AsNoTracking()
                .Include(c => c.Locality)
                .Include(c => c.CollegeCourses!).ThenInclude(cc => cc.Course)
                .Where(c => pageIds.Contains(c.InstituteId))
                .ToListAsync();

            // IN (...) does not preserve the order from pageIds, so restore it.
            var collegeOrder = pageIds.Select((id, index) => new { id, index })
                .ToDictionary(x => x.id, x => x.index);
            colleges = colleges.OrderBy(c => collegeOrder[c.InstituteId]).ToList();

            var localities = await _context.Localities.AsNoTracking()
                .Where(l => l.CityId == city.CityId && l.IsActive &&
                    l.Colleges!.Any(c => c.IsActive))
                .OrderBy(l => l.LocalityName)
                .ToListAsync();

            var offeredCategoryIds = await _context.CollegeCourses.AsNoTracking()
                .Where(cc => cc.IsActive && cc.College != null && cc.College.IsActive &&
                    cc.College.CityId == city.CityId && cc.Course != null && cc.Course.IsActive)
                .Select(cc => cc.Course!.CategoryId)
                .Distinct()
                .ToListAsync();

            var categories = await _context.CourseCategories.AsNoTracking()
                .Where(c => c.IsActive &&
                    (offeredCategoryIds.Contains(c.CategoryId) ||
                     (c.ParentCategoryId.HasValue &&
                      _context.CourseCategories.Any(parent =>
                          parent.CategoryId == c.ParentCategoryId.Value && parent.IsActive &&
                          offeredCategoryIds.Contains(parent.CategoryId)))))
                .OrderBy(c => c.ParentCategoryId)
                .ThenBy(c => c.CategoryName)
                .ToListAsync();

            var parentCategories = categories.Where(c => c.ParentCategoryId == null)
                .Select(c => new CollegeDirectoryCategoryViewModel
                {
                    CategoryId = c.CategoryId,
                    CategoryName = c.CategoryName ?? "Other",
                    CategorySlug = c.CategorySlug,
                    Children = categories.Where(child => child.ParentCategoryId == c.CategoryId)
                        .Select(child => new CollegeDirectoryCategoryLinkViewModel
                        {
                            CategoryName = child.CategoryName ?? "Courses",
                            CategorySlug = child.CategorySlug
                        }).ToList()
                }).ToList();

            var model = new CollegeDirectoryViewModel
            {
                CityName = city.CityName ?? "Bangalore",
                SearchTerm = q,
                SelectedLocalityId = localityId,
                TotalColleges = totalColleges,
                CurrentPage = page,
                TotalPages = (int)Math.Ceiling(totalColleges / (double)pageSize),
                Colleges = colleges,
                Localities = localities,
                Categories = parentCategories
            };

            ViewBag.Title = "Colleges in Bangalore | Bangalore Colleges Directory";
            ViewBag.Description = "Explore colleges in Bangalore. Search and compare colleges by name, course and locality.";
            ViewBag.Canonical = "/colleges/";

            // Admin SEO content for /colleges (page 1 only, so paged URLs don't repeat it).
            if (page <= 1) await LoadSeoPageContentAsync();

            return View("Directory", model);
        }

        // ===== SEO URL: /{course}-tutions-in-{city} =====
        // Handles both slug styles without touching the database:
        //   /cbse-tutions-in-bangalore  -> course = "cbse"  -> tries slug "cbse-tutions", then "cbse"
        //   /maths-tutions-in-bangalore -> course = "maths" -> tries slug "maths-tutions", then "maths"
        // Use TuitionUrl.Build(courseSlug, citySlug) to generate links so the
        // "-tutions" suffix is never doubled.
        [HttpGet]
        [Route("{course}-tutions-in-{city}")]
        public async Task<IActionResult> TuitionList(
            string course,
            string city,
            int page = 1,
            string? locality = null,
            string? nsewc = null,
            int? coedId = null,
            int? ownershipId = null,
            string? feesRange = null)
        {
            var requested = course.ToLower();
            var withSuffix = requested + TuitionUrl.Suffix;

            // Tuition courses are non-coaching courses and use this dedicated URL.
            // Prefer the "-tutions" slug when both it and the bare slug exist.
            var tuitionCourse = await _context.Courses
                .AsNoTracking()
                .Where(c =>
                    c.CourseSlug != null &&
                    c.IsActive &&
                    !c.IsCoaching &&
                    (c.CourseSlug.ToLower() == withSuffix ||
                     c.CourseSlug.ToLower() == requested))
                .OrderByDescending(c => c.CourseSlug!.ToLower() == withSuffix)
                .FirstOrDefaultAsync();

            if (tuitionCourse == null)
            {
                // No tuition course with this slug. School-board coaching courses
                // (std-x-cbse, std-xi-xii-isc-coaching, ...) are also reachable as tuition:
                //   /std-xi-xii-isc-tutions-in-bangalore -> course "std-xi-xii-isc-coaching"
                // JEE/NEET and other non-board coaching courses are not exposed this way.
                var coachingSlug = requested + CoachingUrl.Suffix;

                var viaCoaching = await _context.Courses
                    .AsNoTracking()
                    .Where(c =>
                        c.CourseSlug != null &&
                        c.IsActive &&
                        c.IsCoaching &&
                        (c.CourseSlug.ToLower() == coachingSlug ||
                         c.CourseSlug.ToLower() == requested))
                    .OrderByDescending(c => c.CourseSlug!.ToLower() == coachingSlug)
                    .FirstOrDefaultAsync();

                if (viaCoaching == null || !TuitionUrl.HasAnyBoardToken(viaCoaching.CourseSlug!))
                    return NotFound();

                // 301 /std-xi-xii-isc-coaching-tutions-in-bangalore to the clean URL.
                if (requested.EndsWith(CoachingUrl.Suffix, StringComparison.Ordinal))
                {
                    var cleanPath = TuitionUrl.Build(CoachingUrl.BaseSlug(viaCoaching.CourseSlug!), city);
                    return RedirectPermanent(cleanPath + Request.QueryString.Value);
                }

                HttpContext.Items[TuitionViaCoachingKey] = true;

                return await List(
                    viaCoaching.CourseSlug!,
                    city,
                    page,
                    locality,
                    nsewc,
                    coedId,
                    ownershipId,
                    feesRange);
            }

            // 301 doubled URLs such as /cbse-tutions-tutions-in-bangalore
            // to the clean /cbse-tutions-in-bangalore.
            if (requested.EndsWith(TuitionUrl.Suffix, StringComparison.Ordinal))
            {
                var cleanPath = TuitionUrl.Build(tuitionCourse.CourseSlug!, city);
                if (!string.Equals(Request.Path.Value, cleanPath, StringComparison.OrdinalIgnoreCase))
                    return RedirectPermanent(cleanPath + Request.QueryString.Value);
            }

            // Tuition pages for a board (e.g. cbse-tutions) also list institutes that are
            // attached to that board's coaching courses in tb_college_courses, so the page
            // is populated without copying or re-mapping any data.
            HttpContext.Items[TuitionCourseIdsKey] =
                await ResolveTuitionCourseIdsAsync(tuitionCourse);

            // Pass the REAL course slug so List() resolves the right course record.
            return await List(
                tuitionCourse.CourseSlug!,
                city,
                page,
                locality,
                nsewc,
                coedId,
                ownershipId,
                feesRange);
        }

        private const string TuitionCourseIdsKey = "TuitionCourseIds";
        private const string TuitionViaCoachingKey = "TuitionViaCoaching";
        private const string CoachingListingKey = "CoachingListing";

        // Only courses explicitly intended to use a clean coaching URL omit
        // "-coaching" from the public URL. All other coaching courses retain it.
        private static bool UsesCleanCoachingUrl(string? courseSlug) =>
            string.Equals(courseSlug, "microlight-flying", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Returns the course ids a tuition page should list.
        /// For a board tuition course ("{board}-tutions" where board is cbse, icse, isc,
        /// sslc, igcse or ib) this is the tuition course itself plus every active coaching
        /// course whose slug carries that board token (std-x-cbse, std-ix-x-cbse, ...).
        /// Any other tuition course lists only itself. New courses are picked up
        /// automatically; nothing is hard-coded per course id.
        /// </summary>
        private async Task<int[]> ResolveTuitionCourseIdsAsync(Course tuitionCourse)
        {
            var board = TuitionUrl.BoardKey(tuitionCourse.CourseSlug);
            if (board == null)
                return new[] { tuitionCourse.CourseId };

            return await _cache.GetOrCreateAsync($"tuition-course-ids:{tuitionCourse.CourseId}", async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);

                var candidates = await _context.Courses
                    .AsNoTracking()
                    .Where(c => c.IsActive &&
                                c.IsCoaching &&
                                c.CourseSlug != null &&
                                c.CourseSlug.Contains(board))
                    .Select(c => new { c.CourseId, c.CourseSlug })
                    .ToListAsync();

                return candidates
                    .Where(c => TuitionUrl.HasBoardToken(c.CourseSlug!, board))
                    .Select(c => c.CourseId)
                    .Append(tuitionCourse.CourseId)
                    .Distinct()
                    .ToArray();
            }) ?? new[] { tuitionCourse.CourseId };
        }

        // ===== SEO URL: /{course}-coaching-in-{city} =====
        [HttpGet]
        [Route("{course}-coaching-in-{city}")]
        public async Task<IActionResult> CoachingList(
            string course,
            string city,
            int page = 1,
            string? locality = null,
            string? nsewc = null,
            int? coedId = null,
            int? ownershipId = null,
            string? feesRange = null)
        {
            ViewBag.IsCoaching = true;

            // School-board coaching courses whose slug ends in "-coaching"
            // (e.g. std-xi-xii-isc-coaching) are served only on the tuition URL:
            //   /std-xi-xii-isc-coaching-in-bangalore -> 301 /std-xi-xii-isc-tutions-in-bangalore
            // so one course never has two public listing URLs.
            var requested = course.ToLower();
            var suffixed = requested + CoachingUrl.Suffix;

            var tuitionOnly = await _context.Courses
                .AsNoTracking()
                .Where(c =>
                    c.CourseSlug != null &&
                    c.IsActive &&
                    c.IsCoaching &&
                    (c.CourseSlug.ToLower() == requested || c.CourseSlug.ToLower() == suffixed) &&
                    c.CourseSlug.ToLower().EndsWith(CoachingUrl.Suffix))
                .Select(c => c.CourseSlug)
                .FirstOrDefaultAsync();

            if (tuitionOnly != null && TuitionUrl.HasAnyBoardToken(tuitionOnly))
            {
                var tuitionPath = TuitionUrl.Build(CoachingUrl.BaseSlug(tuitionOnly), city);
                return RedirectPermanent(tuitionPath + Request.QueryString.Value);
            }

            // Preserve category coaching URLs such as:
            // /tennis-coaching-in-bangalore
            // /swimming-coaching-in-bangalore
            // These are category pages, not legacy individual-course URLs.
            var coachingCategory = await _context.CourseCategories
                .AsNoTracking()
                .FirstOrDefaultAsync(c =>
                    c.IsActive &&
                    c.CategorySlug != null &&
                    c.CategorySlug.ToLower() == requested &&
                    _context.Courses.Any(courseRow =>
                        courseRow.IsActive &&
                        courseRow.IsCoaching &&
                        courseRow.CategoryId == c.CategoryId));

            if (coachingCategory != null)
            {
                HttpContext.Items[CoachingListingKey] = true;
                return await ListByCategory(
                    coachingCategory.CategoryId,
                    city,
                    page,
                    locality,
                    nsewc,
                    coedId,
                    ownershipId,
                    feesRange);
            }

            // Keep the "-coaching" URL for normal coaching courses such as
            // badminton. Only selected courses (currently microlight-flying)
            // use the shorter clean URL.
            if (UsesCleanCoachingUrl(requested))
            {
                var cleanPath = $"/{course}-in-{city}";
                return RedirectPermanent(cleanPath + Request.QueryString.Value);
            }

            HttpContext.Items[CoachingListingKey] = true;
            return await List(course, city, page, locality, nsewc,
                coedId, ownershipId, feesRange);
        }

        // ===== SEO URL: /{course}-in-{city} (clean coaching URL) =====
        [HttpGet]
        [Route("{course:regex(^(?!(.*-)?schools$)(?!.*-(coaching|colleges|tutions)$).+$)}-in-{city}")]
        public async Task<IActionResult> CoachingListClean(
            string course,
            string city,
            int page = 1,
            string? locality = null,
            string? nsewc = null,
            int? coedId = null,
            int? ownershipId = null,
            string? feesRange = null)
        {
            HttpContext.Items[CoachingListingKey] = true;

            // If a coaching course is requested without "-coaching", send it
            // to the established coaching URL unless it is configured for the
            // clean URL format (for example, microlight-flying).
            if (!UsesCleanCoachingUrl(course))
            {
                var isCoachingCourse = await _context.Courses
                    .AsNoTracking()
                    .AnyAsync(c => c.IsActive && c.IsCoaching &&
                        c.CourseSlug != null &&
                        c.CourseSlug.ToLower() == course.ToLower());

                var isCoachingCategory = await _context.CourseCategories
                    .AsNoTracking()
                    .AnyAsync(c => c.IsActive &&
                        c.CategorySlug != null &&
                        c.CategorySlug.ToLower() == course.ToLower() &&
                        _context.Courses.Any(cr => cr.IsActive && cr.IsCoaching &&
                            cr.CategoryId == c.CategoryId));

                if (isCoachingCourse || isCoachingCategory)
                    return RedirectPermanent(
                        $"/{course}-coaching-in-{city}" + Request.QueryString.Value);
            }

            return await List(
                course,
                city,
                page,
                locality,
                nsewc,
                coedId,
                ownershipId,
                feesRange);
        }

        // ===== SEO URL: /{course}-colleges-in-{city} =====
        [HttpGet]
        [Route("{course}-colleges-in-{city}")]
        public async Task<IActionResult> List(
            string course,
            string city,
            int page = 1,
            string? locality = null,
            string? nsewc = null,
            int? coedId = null,
            int? ownershipId = null,
            string? feesRange = null)
        {
            // Trailing slash redirect
            if (Request.Path.Value?.EndsWith("/") == true)
            {
                var canonical = Request.Path.Value.TrimEnd('/');
                if (Request.QueryString.HasValue)
                    canonical += Request.QueryString.Value;
                return RedirectPermanent(canonical);
            }

            int pageSize = 10;

            // Resolve a database-configured combined listing first. If no group
            // exists for this slug, retain the existing individual course/page logic.
            Course? courseObj = null;
            string requestPath = HttpContext.Request.Path.Value ?? string.Empty;
            bool isCoaching = requestPath.Contains("-coaching-in-", StringComparison.OrdinalIgnoreCase)
                || HttpContext.Items[CoachingListingKey] is true;
            bool isTuition = requestPath.Contains("-tutions-in-", StringComparison.OrdinalIgnoreCase);
            int? specializationId = null;
            string? pageDisplayName = null;   // optional override from course_pages.display_name
            string? groupDisplayName = null;
            int[] listingCourseIds;
            bool isMultiCourseTuition = false;
            int[] groupSpecializationIds = Array.Empty<int>();
            bool tuitionViaCoaching = isTuition && HttpContext.Items[TuitionViaCoachingKey] is true;

            var listingGroup = await _context.CourseListingGroups
                .FirstOrDefaultAsync(g => g.GroupSlug == course && g.IsActive && g.IsCoaching == isCoaching);

            if (listingGroup != null)
            {
                groupDisplayName = listingGroup.GroupName;
                listingCourseIds = await _context.CourseListingGroupCourses
                    .Where(gc => gc.GroupId == listingGroup.GroupId)
                    .Join(_context.Courses.Where(c => c.IsActive && c.IsCoaching == isCoaching),
                        gc => gc.CourseId,
                        c => c.CourseId,
                        (gc, c) => c.CourseId)
                    .Distinct()
                    .ToArrayAsync();

                // Specializations picked on their own, e.g. Diploma - Game Arts Professional.
                var groupSpecializations = await _context.CourseListingGroupSpecializations
                    .Where(gs => gs.GroupId == listingGroup.GroupId)
                    .Join(_context.Specializations.Where(x => x.IsActive && !x.IsDeprecated),
                        gs => gs.SpecializationId,
                        x => x.SpecializationId,
                        (gs, x) => new { x.SpecializationId, x.CourseId })
                    .Join(_context.Courses.Where(c => c.IsActive && c.IsCoaching == isCoaching),
                        x => x.CourseId,
                        c => c.CourseId,
                        (x, c) => new { x.SpecializationId, x.CourseId })
                    .ToListAsync();

                groupSpecializationIds = groupSpecializations
                    .Select(x => x.SpecializationId)
                    .Distinct()
                    .ToArray();

                if (listingCourseIds.Length == 0 && groupSpecializationIds.Length == 0)
                    return NotFound();

                // Representative course is used only for legacy metadata and SEO lookups.
                var representativeId = listingCourseIds.Length > 0
                    ? listingCourseIds[0]
                    : groupSpecializations[0].CourseId;
                courseObj = await _context.Courses
                    .Include(c => c.Level)
                    .Include(c => c.Category)
                    .FirstOrDefaultAsync(c => c.CourseId == representativeId);
            }
            else
            {
                // First try CoursePages
                var pageObj = _context.CoursePages
                    .FirstOrDefault(p => p.PageSlug != null &&
                        p.PageSlug.ToLower() == course.ToLower() && p.IsActive);

                if (pageObj != null)
                {
                    specializationId = pageObj.SpecializationId;
                    pageDisplayName = pageObj.DisplayName;
                    courseObj = _context.Courses
                        .Include(c => c.Level)
                        .Include(c => c.Category)
                        .FirstOrDefault(c => c.CourseId == pageObj.CourseId);
                }
                else
                {
                    // Fallback to the individual course slug
                    courseObj = _context.Courses
                        .Include(c => c.Level)
                        .Include(c => c.Category)
                        .FirstOrDefault(c => c.CourseSlug != null &&
                            c.CourseSlug.ToLower() == course.ToLower());

                    if (courseObj == null)
                    {
                        var category = _context.CourseCategories
                            .FirstOrDefault(c => c.CategorySlug != null &&
                                c.CategorySlug.ToLower() == course.ToLower());

                        if (category == null)
                            return Content($"No course or category found for: '{course}'");

                        return await ListByCategory(category.CategoryId, city, page,
                            locality, nsewc, coedId, ownershipId, feesRange);
                    }

                    if (isCoaching && !courseObj.IsCoaching)
                        return NotFound();

                    if (isTuition && courseObj.IsCoaching && !tuitionViaCoaching)
                        return NotFound();
                }

                if (courseObj == null)
                    return NotFound();

                if (isTuition &&
                    HttpContext.Items[TuitionCourseIdsKey] is int[] tuitionIds &&
                    tuitionIds.Contains(courseObj.CourseId) &&
                    tuitionIds.Length > 1)
                {
                    listingCourseIds = tuitionIds;
                    isMultiCourseTuition = true;
                }
                else
                {
                    listingCourseIds = new[] { courseObj.CourseId };
                }
            }

            if (courseObj == null)
                return NotFound();

            var cityObj = await _cityResolver.ResolveAsync(city);

            if (cityObj == null)
                return NotFound();

            // Course rows that qualify a college for this page: a listed course (narrowed
            // to the page's specialization, if any) OR a specialization in the group.
            var matchingCourses = _context.CollegeCourses.Where(cc =>
                cc.IsActive &&
                ((listingCourseIds.Contains(cc.CourseId) &&
                    (!specializationId.HasValue || cc.SpecializationId == specializationId.Value)) ||
                 (cc.SpecializationId != null &&
                    groupSpecializationIds.Contains(cc.SpecializationId.Value))));

            // Base query
            var baseQuery = _context.Colleges
                .Include(c => c.City)
                .Include(c => c.Ownership)
                .Include(c => c.Coed)
                .Include(c => c.Locality)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.Course)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.SpecializationNav)
                .Where(c =>
                    c.CityId == cityObj.CityId &&
                    c.IsActive &&
                    matchingCourses.Any(cc => cc.InstituteId == c.InstituteId));

            // Filter dropdowns
                ViewBag.Localities = _context.Localities
                    .Where(l =>
                        l.CityId == cityObj.CityId &&
                        l.Colleges!.Any(c => matchingCourses.Any(cc => cc.InstituteId == c.InstituteId)))
                    .OrderBy(l => l.LocalityName)
                    .Select(l => new { l.LocalityId, l.LocalityName })
                    .ToList();

                ViewBag.NsewcOptions = _context.Localities
                    .Where(l =>
                        l.CityId == cityObj.CityId &&
                        l.Nsewc != null &&
                        l.Nsewc != "" &&
                        l.Colleges!.Any(c => matchingCourses.Any(cc => cc.InstituteId == c.InstituteId)))
                    .Select(l => l.Nsewc!.ToLower())
                    .Distinct()
                    .ToList();

				ViewBag.CoedOptions = _context.Coeds
					.Where(co => baseQuery.Any(c => c.CoedId == co.CoedId))
					.OrderBy(co => co.CoedId)
					.Select(co => new { co.CoedId, co.CoedName })
					.ToList();

				ViewBag.OwnerOptions = baseQuery
					.Include(c => c.Ownership)
					.Where(c => c.Ownership != null &&
								c.Ownership.InstOwnershipType != null)
					.Select(c => new
					{
						c.InstOwnershipId,
						Type = c.Ownership!.InstOwnershipType
					})
					.Distinct()
					.OrderBy(o => o.Type)
					.ToList();
            // Apply filters
            var query = ApplyFilters(
                baseQuery,
                locality,
                nsewc,
                coedId,
                ownershipId);

            // Ordering
            var rankCategory = CollegeRankOrdering.NirfCategoryFor($"{course} {courseObj.Category?.CategoryName}");

            // For combined (non-coaching) listing groups such as Design (B.Des + M.Des), rank
            // institutes that offer EVERY course in the group first and badge them in the view.
            int[] priorityInstituteIds = Array.Empty<int>();
            if (listingGroup != null && !isCoaching && listingCourseIds.Length > 1)
            {
                var requiredCount = listingCourseIds.Length;
                priorityInstituteIds = await _context.CollegeCourses.AsNoTracking()
                    .Where(cc => cc.IsActive && cc.College != null && cc.College.IsActive &&
                        cc.College.CityId == cityObj.CityId &&
                        listingCourseIds.Contains(cc.CourseId))
                    .GroupBy(cc => cc.College!.InstituteId)
                    .Where(g => g.Select(x => x.CourseId).Distinct().Count() == requiredCount)
                    .Select(g => g.Key)
                    .ToArrayAsync();
            }
            ViewBag.PriorityInstituteIds = priorityInstituteIds;

            var ordered = query.OrderByNirf(_context.InstituteRankings, rankCategory, out var rankYear,
                priorityInstituteIds.Length > 0 ? priorityInstituteIds : null);
            ViewBag.RankCategory = rankCategory;
            ViewBag.RankYear = rankYear;

            // Pagination
            var pageResult = ApplyPaging(
                ordered,
                query,
                page,
                pageSize);

            int totalRecords = pageResult.TotalRecords;
            var collegeList = pageResult.Colleges;

            // Build display name (supports specialization pages)
				string courseDisplayName =
                listingGroup != null
                    ? groupDisplayName!
                    : !string.IsNullOrWhiteSpace(pageDisplayName)
                        ? pageDisplayName.Trim()
                        : await _displayNameService.GetCourseDisplayNameAsync(
                        courseObj.CourseId,
                        courseObj.CourseName ?? string.Empty,
                        specializationId);

				// ViewBag
				ViewBag.TotalRecords = totalRecords;
				ViewBag.TotalPages = (int)Math.Ceiling((double)totalRecords / pageSize);
				ViewBag.CurrentPage = page;
				// The view appends "-tutions-in-" itself when building
				// pagination/filter links, so expose the slug without that suffix.
				ViewBag.Course = isTuition ? TuitionUrl.BaseSlug(tuitionViaCoaching ? CoachingUrl.BaseSlug(course) : course) : course;
				ViewBag.City = city;
				ViewBag.CourseId = (listingGroup == null && !isMultiCourseTuition) ? courseObj.CourseId : (int?)null;
                ViewBag.CourseIds = listingCourseIds;
                ViewBag.SpecializationIds = groupSpecializationIds;
				ViewBag.SpecializationId = specializationId;
				
				ViewBag.CourseName = courseDisplayName;
				ViewBag.CityName = cityObj.CityName;

				PopulateFilterState(
                    locality,
                    nsewc,
                    coedId,
                    ownershipId,
                    feesRange);
                ViewBag.IsCoaching = isCoaching;
                ViewBag.IsTuition = isTuition;
				
                ViewBag.Specializations = (listingGroup == null && !isMultiCourseTuition)
                    ? _context.Specializations
                        .Where(s => s.CourseId == courseObj.CourseId && s.IsActive)
                        .OrderBy(s => s.SpecializationName)
                        .ToList()
                    : new List<Specialization>();

                var tuitionName = TuitionUrl.StripTuitionWord(
                    tuitionViaCoaching ? CoachingUrl.StripCoachingWord(courseDisplayName) : courseDisplayName);
                var coachingName = CoachingUrl.StripCoachingWord(courseDisplayName);

                ViewBag.Title = isTuition
                    ? $"{tuitionName} Tutions in {cityObj.CityName} ({totalRecords} Tution Institutes)"
                    : isCoaching
                        ? $"{coachingName} Coaching in {cityObj.CityName}"
                        : $"{courseDisplayName} Colleges in {cityObj.CityName} ({totalRecords} Colleges)";

                if (page > 1)
                    ViewBag.Title += $" - Page {page}";

                ViewBag.Description = isTuition
                    ? $"Find {tuitionName} tution classes and institutes in {cityObj.CityName}. Compare locations and contact details."
                    : isCoaching
                        ? $"Find the best {coachingName} coaching institutes in {cityObj.CityName}. Compare fees, reviews, admission details and more."
                        : $"Explore {totalRecords} {courseDisplayName} colleges in {cityObj.CityName}. Compare fees, admission details, placements and more.";

            // Load page-specific SEO content by the actual public URL.
            // Existing college SEO content remains available as a fallback.
            await LoadSeoPageContentAsync();
            if (HttpContext.Items[CoachingListingKey] is true)
                ViewBag.Canonical = Request.Path.Value;
            if (string.IsNullOrWhiteSpace(ViewBag.IntroContent as string))
                ViewBag.TopContent = _context.SeoContentColleges
                    .AsNoTracking()
                    .FirstOrDefault(x => x.CityId == cityObj.CityId &&
                        x.CourseId == courseObj.CourseId && x.PageType == "List" &&
                        x.Section == "Top" && x.IsActive)?.Content is string legacyTop
                            ? SanitizeSeoHtml(legacyTop) : string.Empty;

            return View("Index", collegeList);
        }

        // List by category. Coaching category URLs (for example,
        // /sports-coaching-in-bangalore) include every active coaching course
        // in the category and display the matching course names on each institute card.
        private async Task<IActionResult> ListByCategory(int categoryId, string city, int page,
            string? locality, string? nsewc, int? coedId, int? ownershipId, string? feesRange)
        {
            int pageSize = 10;
            page = Math.Max(1, page);

            bool isCoachingCategory = (Request.Path.Value ?? string.Empty)
                .Contains("-coaching-in-", StringComparison.OrdinalIgnoreCase)
                || HttpContext.Items[CoachingListingKey] is true;

            var cityObj = _context.Cities
                .FirstOrDefault(c => c.CitySlug != null &&
                    c.CitySlug.ToLower() == city.ToLower());

            if (cityObj == null)
                return Content($"No city found for: '{city}'");

            var category = _context.CourseCategories.Find(categoryId);
            if (category == null)
                return NotFound();

            // Resolve qualifying course IDs dynamically. No course IDs or
            // individual sports are hardcoded; future active coaching courses
            // in this category are included automatically.
            var categoryCourseIds = _context.Courses
                .AsNoTracking()
                .Where(c => c.IsActive &&
                    c.CategoryId == categoryId &&
                    (!isCoachingCategory || c.IsCoaching))
                .Select(c => c.CourseId)
                .ToArray();

            var baseQuery = _context.Colleges
                .Include(c => c.City)
                .Include(c => c.Ownership)
                .Include(c => c.Coed)
                .Include(c => c.Locality)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.Course)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.SpecializationNav)
                .Where(c => c.CityId == cityObj.CityId &&
                    c.IsActive &&
                    c.CollegeCourses!.Any(cc =>
                        categoryCourseIds.Contains(cc.CourseId) &&
                        cc.IsActive));

            var query = ApplyFilters(
                baseQuery,
                locality,
                nsewc,
                coedId,
                ownershipId);

            var rankCategory = CollegeRankOrdering.NirfCategoryFor(category?.CategoryName);
            var ordered = query.OrderByNirf(_context.InstituteRankings, rankCategory, out var rankYear);
            ViewBag.RankCategory = rankCategory;
            ViewBag.RankYear = rankYear;
            var pageResult = ApplyPaging(ordered, query, page, pageSize);

            int totalRecords = pageResult.TotalRecords;
            var collegeList = pageResult.Colleges;

            ViewBag.TotalRecords = totalRecords;
            ViewBag.TotalPages = (int)Math.Ceiling((double)totalRecords / pageSize);
            ViewBag.CurrentPage = page;
            ViewBag.Course = category.CategorySlug ?? "category";
            ViewBag.CourseIds = categoryCourseIds;
            ViewBag.CourseId = null;
            ViewBag.City = city;
            ViewBag.CourseName = category.CategoryName;
            ViewBag.CityName = cityObj.CityName;
            ViewBag.IsCoaching = isCoachingCategory;

            PopulateFilterState(
                locality,
                nsewc,
                coedId,
                ownershipId,
                feesRange);

            // Build filter options from the same set of qualifying courses
            // used by the listing, so unrelated category institutes do not appear.
            ViewBag.Localities = _context.Localities
                .Where(l => l.CityId == cityObj.CityId &&
                    l.Colleges!.Any(c => c.IsActive &&
                        c.CollegeCourses!.Any(cc =>
                            categoryCourseIds.Contains(cc.CourseId) && cc.IsActive)))
                .OrderBy(l => l.LocalityName)
                .Select(l => new { l.LocalityId, l.LocalityName })
                .ToList();

            ViewBag.NsewcOptions = _context.Localities
                .Where(l => l.CityId == cityObj.CityId &&
                    l.Nsewc != null && l.Nsewc != "" &&
                    l.Colleges!.Any(c => c.IsActive &&
                        c.CollegeCourses!.Any(cc =>
                            categoryCourseIds.Contains(cc.CourseId) && cc.IsActive)))
                .Select(l => l.Nsewc!.ToLower())
                .Distinct()
                .ToList();

            ViewBag.CoedOptions = _context.Coeds
                .Where(co => baseQuery.Any(c => c.CoedId == co.CoedId))
                .OrderBy(co => co.CoedId)
                .Select(co => new { co.CoedId, co.CoedName })
                .ToList();

            ViewBag.OwnerOptions = baseQuery
                .Where(c => c.Ownership != null &&
                    c.Ownership.InstOwnershipType != null)
                .Select(c => new
                {
                    c.InstOwnershipId,
                    Type = c.Ownership!.InstOwnershipType
                })
                .Distinct()
                .OrderBy(o => o.Type)
                .ToList();

            ViewBag.Title = isCoachingCategory
                ? $"{category.CategoryName} Coaching Institutes in {cityObj.CityName} ({totalRecords} Institutes)"
                : $"{category.CategoryName} Colleges in {cityObj.CityName} ({totalRecords} Colleges)";

            if (page > 1)
                ViewBag.Title += $" - Page {page}";

            ViewBag.Description = isCoachingCategory
                ? $"Explore {category.CategoryName?.ToLowerInvariant()} coaching institutes in {cityObj.CityName}. Compare academies, training centres, locations and contact details."
                : $"Explore {totalRecords} {category.CategoryName} colleges in {cityObj.CityName}. Compare fees, admission details, placements and more.";

            await LoadSeoPageContentAsync();
            if (HttpContext.Items[CoachingListingKey] is true)
                ViewBag.Canonical = Request.Path.Value;
            if (string.IsNullOrWhiteSpace(ViewBag.IntroContent as string))
                ViewBag.TopContent = _context.SeoContentColleges
                    .AsNoTracking()
                    .FirstOrDefault(x => x.CityId == cityObj.CityId &&
                        x.CourseId == null && x.PageType == "List" &&
                        x.Section == "Top" && x.IsActive)?.Content is string legacyTop
                            ? SanitizeSeoHtml(legacyTop) : string.Empty;

            return View("Index", collegeList);
        }

    /// <summary>
    /// Loads SEO Content Manager data for the current public listing URL.
    /// Rich HTML is decoded once only when an older row is visibly entity-encoded,
    /// then sanitized before it is ever passed to Html.Raw in the Razor view.
    /// </summary>
    private async Task LoadSeoPageContentAsync()
    {
        // Request.Path excludes the query string; normalize the path to match
        // the URL format stored by the SEO Content Manager.
        var path = (Request.Path.Value ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(path)) return;

        path = path.Split('?', '#')[0].Trim();
        if (!path.StartsWith("/", StringComparison.Ordinal))
            path = "/" + path;
        if (path.Length > 1)
            path = path.TrimEnd('/');
        path = path.ToLowerInvariant();

        // The admin's Page URL is free text, so tolerate case, surrounding spaces and a
        // trailing slash ("/tennis-coaching-in-bangalore/" is what the directory links use).
        var page = await _context.SeoPageContents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.IsPublished && x.PageUrl != null &&
                (x.PageUrl.Trim().ToLower() == path ||
                 x.PageUrl.Trim().ToLower() == path + "/"));

        if (page == null) return;

        if (!string.IsNullOrWhiteSpace(page.MetaTitle)) ViewBag.Title = page.MetaTitle;
        if (!string.IsNullOrWhiteSpace(page.MetaDescription)) ViewBag.Description = page.MetaDescription;
        if (!string.IsNullOrWhiteSpace(page.H1Heading)) ViewBag.H1Heading = page.H1Heading;
        if (!string.IsNullOrWhiteSpace(page.CanonicalUrl)) ViewBag.Canonical = page.CanonicalUrl;

        ViewBag.IntroContent = SanitizeSeoHtml(page.IntroContent);
        ViewBag.MainContent = SanitizeSeoHtml(page.MainContent);
        ViewBag.BottomContent = SanitizeSeoHtml(page.BottomContent);
        ViewBag.FaqContent = SanitizeSeoHtml(page.FaqContent);
    }

    private static string SanitizeSeoHtml(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;

        var html = value.Trim();
        // Some legacy SEO rows contain a mixture of real HTML tags and
        // HTML-encoded tags (for example: <p>&lt;h2&gt;Heading&lt;/h2&gt;</p>).
        // Decode once whenever encoded tag delimiters are present, even if the
        // content also contains real HTML tags. Then sanitize the resulting HTML.
        if (html.Contains("&lt;", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("&#60;", StringComparison.OrdinalIgnoreCase))
        {
            html = WebUtility.HtmlDecode(html);
        }

        // The page H1 is managed separately in H1Heading. Remove article H1 tags
        // to prevent a second H1 while retaining the heading text.
        html = Regex.Replace(html, @"<\s*/?\s*h1\b[^>]*>", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var sanitizer = new HtmlSanitizer();
        return sanitizer.Sanitize(html);
    }

    private IQueryable<College> ApplyFilters(
        IQueryable<College> query,
        string? locality,
        string? nsewc,
        int? coedId,
        int? ownershipId)
    {
        if (!string.IsNullOrWhiteSpace(locality) &&
            int.TryParse(locality, out int localityId))
        {
            query = query.Where(c => c.LocalityId == localityId);
        }

        if (!string.IsNullOrWhiteSpace(nsewc))
        {
            query = query.Where(c =>
                c.Locality != null &&
                c.Locality.Nsewc != null &&
                c.Locality.Nsewc.ToLower() == nsewc.ToLower());
        }

        if (coedId.HasValue)
        {
            query = query.Where(c => c.CoedId == coedId.Value);
        }

        if (ownershipId.HasValue)
        {
            query = query.Where(c => c.InstOwnershipId == ownershipId.Value);
        }

        return query;
    }
    private (int TotalRecords, List<College> Colleges) ApplyPaging(
    IQueryable<College> orderedQuery,
    IQueryable<College> filteredQuery,
    int page,
    int pageSize)
        {
            int totalRecords = filteredQuery.Count();

            var colleges = orderedQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            return (totalRecords, colleges);
        }
    private IQueryable<College> ApplyOrdering(IQueryable<College> query)
        {
            return query
                .OrderBy(c =>
                    c.ListingRank == null || c.ListingRank == 0
                        ? 2
                        : c.IsSponsored ? 1 : 0)
                .ThenBy(c =>
                    c.ListingRank == null || c.ListingRank == 0
                        ? c.InstituteName
                        : null)
                .ThenBy(c => c.ListingRank);
        }
    private void PopulateFilterState(
        string? locality,
        string? nsewc,
        int? coedId,
        int? ownershipId,
        string? feesRange)
    {
        ViewBag.SelLocality =
            (!string.IsNullOrWhiteSpace(locality) &&
            int.TryParse(locality, out int selLid))
                ? selLid
                : (int?)null;

        ViewBag.SelNsewc = nsewc;
        ViewBag.SelCoed = coedId;
        ViewBag.SelOwnership = ownershipId;
        ViewBag.SelFees = feesRange;

        ViewBag.FiltersActive =
            locality != null ||
            nsewc != null ||
            coedId != null ||
            ownershipId != null ||
            feesRange != null;

        ViewBag.ShowFilterPanel = true;
    }

        // ===== DETAIL PAGE =====
        [HttpGet("institute/{slug}")]
        public IActionResult Details(string slug)
        {
            var college = _context.Colleges
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Include(c => c.Coed)
                .Include(c => c.Ownership)
                .Include(c => c.State)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.Course)
                .ThenInclude(course => course!.Level)
                .Include(c => c.CollegeCourses!)
                .ThenInclude(cc => cc.SpecializationNav)
                .FirstOrDefault(c => c.InstituteSlug == slug && c.IsActive);

            if (college == null)
            {
                // Try case-insensitive
                college = _context.Colleges
                    .Include(c => c.City)
                    .Include(c => c.Locality)
                    .Include(c => c.Coed)
                    .Include(c => c.Ownership)
                    .Include(c => c.State)
                    .Include(c => c.CollegeCourses!)
                    .ThenInclude(cc => cc.Course)
                    .ThenInclude(course => course!.Level)
                    .Include(c => c.CollegeCourses!)
                    .ThenInclude(cc => cc.SpecializationNav)
                    .FirstOrDefault(c => 
                        c.InstituteSlug != null && 
                        c.InstituteSlug.ToLower() == slug.ToLower());
            }

            if (college == null)
                return Content($"College not found: '{slug}'");

            ViewBag.Title = $"{college.InstituteName} in {college.City?.CityName}";
            ViewBag.Description = $"{college.InstituteName} - Top college in {college.City?.CityName}. Check courses, fees, placements, admission.";
            ViewBag.Canonical = $"/institute/{college.InstituteSlug}";
            ViewBag.InstituteId   = college.InstituteId;
            ViewBag.InstituteName = college.InstituteName;
            ViewBag.Photos        = college.Photos;

            ViewBag.RelatedColleges = _context.Colleges
                .Include(c => c.City)
                .Include(c => c.Locality)
                .Where(c => c.CityId == college.CityId && c.InstituteId != college.InstituteId && c.IsActive)
                .Take(6)
                .ToList();

            return View("Details", college);
        }

        // ===== ENQUIRY SUBMIT =====
        [HttpPost]
        [Route("College/Enquiry/Submit")]
        public async Task<IActionResult> SubmitEnquiry([FromBody] CollegeEnquiryDto dto)
        {
            if (dto == null)
                return BadRequest(new { success = false, message = "No data received" });

            if (!string.IsNullOrWhiteSpace(dto.Honeypot))
                return Ok(new { success = true });

            var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var rateLimitKey = $"college_enquiry_rate_{ip}";
            var minuteKey = $"college_enquiry_hour_{ip}";

            int minuteCount = _cache.GetOrCreate(rateLimitKey, e => {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
                return 0;
            });

            int hourCount = _cache.GetOrCreate(minuteKey, e => {
                e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
                return 0;
            });

            if (minuteCount >= 3 || hourCount >= 10)
                return StatusCode(429, new { success = false, message = "Too many submissions. Please try again later." });

            _cache.Set(rateLimitKey, minuteCount + 1, TimeSpan.FromMinutes(1));
            _cache.Set(minuteKey, hourCount + 1, TimeSpan.FromHours(1));

            if (!string.IsNullOrWhiteSpace(dto.RecaptchaToken))
            {
                bool isHuman = await _recaptchaService.IsValidAsync(dto.RecaptchaToken, ip);
                if (!isHuman)
                    return BadRequest(new { success = false, message = "Verification failed." });
            }

            var dupKey = $"college_dup_{dto.Email}_{dto.InstituteId}";
            if (_cache.TryGetValue(dupKey, out _))
                return Ok(new { success = true });

            _cache.Set(dupKey, true, TimeSpan.FromMinutes(5));

            var enquiry = new CollegeEnquiry
            {
                Name = dto.Name,
                Email = dto.Email,
                Phone = dto.Phone,
                Message = dto.Message,
                InstituteId = dto.InstituteId,
                CourseId = dto.CourseId,
                PageUrl = dto.PageUrl,
                QueryType = dto.QueryType ?? "Admission Enquiry",
                EntryDate = DateTime.Now
            };

            try
            {
                _context.CollegeEnquiries.Add(enquiry);
                _context.SaveChanges();
            }
            catch (Exception ex)
            {
                Console.WriteLine("College enquiry save failed: " + ex.Message);
            }

            string? collegeEmail = null;
            if (dto.InstituteId > 0)
            {
                var college = _context.Colleges.Find(dto.InstituteId);
                collegeEmail = college?.Email;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(collegeEmail))
                {
                    _emailService.SendEnquiryEmail(
                        toEmail: collegeEmail,
                        instituteName: dto.College ?? "",
                        fromName: dto.Name ?? "",
                        fromEmail: dto.Email ?? "",
                        fromPhone: dto.Phone ?? "",
                        course: dto.CourseId?.ToString() ?? "",
                        message: dto.Message ?? "",
                        queryType: dto.QueryType ?? "Admission Enquiry",
                        pageUrl: dto.PageUrl ?? ""
                    );
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("College email send failed: " + ex.Message);
            }

            return Ok(new { success = true });
        }
    }
}
