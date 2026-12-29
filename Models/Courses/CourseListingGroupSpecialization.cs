using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SchoolProject.Models.Courses
{
    [Table("tb_course_listing_group_specializations")]
    public class CourseListingGroupSpecialization
    {
        [Key]
        [Column("group_specialization_id")]
        public int GroupSpecializationId { get; set; }

        [Column("group_id")]
        public int GroupId { get; set; }

        [Column("specialization_id")]
        public int SpecializationId { get; set; }
    }
}
