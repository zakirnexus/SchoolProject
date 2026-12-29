using System.ComponentModel.DataAnnotations;

namespace SchoolProject.Models.Courses
{
    public class CoursePageAdminViewModel
    {
        public int PageId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Select a course.")]
        public int CourseId { get; set; }

        public int? SpecializationId { get; set; }

        [StringLength(150)]
        public string? PageSlug { get; set; }

        // Optional name used in the page title/H1, e.g. "Fashion Design".
        // Leave blank to let the display name service build it from course + specialization.
        [StringLength(200)]
        public string? DisplayName { get; set; }

        public bool IsActive { get; set; } = true;

        // Mirrors the selected course's IsCoaching flag (saving this page writes it back to the course).
        public bool IsCoaching { get; set; } = true;
    }
}
