using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SchoolProject.Models.Courses
{
    [Table("tb_course_listing_groups")]
    public class CourseListingGroup
    {
        [Key]
        [Column("group_id")]
        public int GroupId { get; set; }

        [Required]
        [Column("group_name")]
        [MaxLength(100)]
        public string GroupName { get; set; } = string.Empty;

        [Required]
        [Column("group_slug")]
        [MaxLength(100)]
        public string GroupSlug { get; set; } = string.Empty;

        [Column("is_active")]
        public bool IsActive { get; set; } = true;

        [Column("is_coaching")]
        public bool IsCoaching { get; set; } = true;
    }
}