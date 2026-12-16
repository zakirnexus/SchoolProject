using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SchoolProject.Models.Courses
{
    [Table("tb_course_listing_group_courses")]
    public class CourseListingGroupCourse
    {
        [Key]
        [Column("group_course_id")]
        public int GroupCourseId { get; set; }

        [Column("group_id")]
        public int GroupId { get; set; }

        [Column("course_id")]
        public int CourseId { get; set; }
    }
}