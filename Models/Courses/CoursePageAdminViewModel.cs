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

        public bool IsActive { get; set; } = true;

        // The sports pages in this admin are coaching listings by default.
        public bool IsCoaching { get; set; } = true;
    }
}
