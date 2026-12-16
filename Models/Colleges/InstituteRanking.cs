using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SchoolProject.Models.Colleges
{
    [Table("tb_ranking_agencies")]
    public class RankingAgency
    {
        [Key] public int AgencyId { get; set; }
        public string Name { get; set; } = "";
    }

    [Table("tb_ranking_categories")]
    public class RankingCategory
    {
        [Key] public int CategoryId { get; set; }
        public int AgencyId { get; set; }
        public string Name { get; set; } = "";
        public RankingAgency? Agency { get; set; }
    }

    [Table("tb_institute_rankings")]
    public class InstituteRanking
    {
        [Key] public int RankingId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Select a college.")]
        public int InstituteId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Select a ranking category.")]
        public int CategoryId { get; set; }

        [Range(2000, 2100)]
        public short RankYear { get; set; }

        [Required] public string Scope { get; set; } = "National";

        [Range(1, 10000)]
        public int RankFrom { get; set; }

        // Leave blank for an exact rank
        [Range(1, 10000)]
        public int? RankTo { get; set; }

        [Column(TypeName = "decimal(8,2)")]
        public decimal? Score { get; set; }

        [Url] public string? SourceUrl { get; set; }

        [ForeignKey(nameof(InstituteId))]
        public College? College { get; set; }
        public RankingCategory? Category { get; set; }
    }
}
