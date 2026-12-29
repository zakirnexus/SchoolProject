using System.ComponentModel.DataAnnotations;

namespace SchoolProject.Models.Courses
{
    public class ListingGroupAdminViewModel
    {
        public int GroupId { get; set; }

        [Required(ErrorMessage = "Enter a group name.")]
        [StringLength(100)]
        public string GroupName { get; set; } = string.Empty;

        // Leave blank to generate from the group name, e.g. "Design" -> /design-colleges-in-bangalore
        [StringLength(100)]
        public string? GroupSlug { get; set; }

        public bool IsActive { get; set; } = true;

        // Must match the IsCoaching flag of every course in the group.
        public bool IsCoaching { get; set; } = false;

        public List<int> CourseIds { get; set; } = new();

        public List<int> SpecializationIds { get; set; } = new();
    }

    public class ListingGroupRow
    {
        public CourseListingGroup Group { get; set; } = new();
        public List<string> CourseNames { get; set; } = new();
    }

    public class ListingGroupSpecializationOption
    {
        public int SpecializationId { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class ListingGroupCourseOption
    {
        public int CourseId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Slug { get; set; }
        public bool IsCoaching { get; set; }
        public bool IsActive { get; set; }
    }
}
