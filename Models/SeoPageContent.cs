using System;
using System.ComponentModel.DataAnnotations;

namespace SchoolProject.Models
{
    public class SeoPageContent
    {
        public int SeoPageContentId { get; set; }

        [Required, StringLength(500)]
        public string PageUrl { get; set; } = string.Empty;

        [Required, StringLength(200)]
        public string PageName { get; set; } = string.Empty;

        [StringLength(300)]
        public string? MetaTitle { get; set; }

        [StringLength(500)]
        public string? MetaDescription { get; set; }

        [StringLength(500)]
        public string? CanonicalUrl { get; set; }

        [StringLength(250)]
        public string? H1Heading { get; set; }

        public string? IntroContent { get; set; }
        public string? MainContent { get; set; }
        public string? BottomContent { get; set; }
        public string? FaqContent { get; set; }

        public bool IsPublished { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
