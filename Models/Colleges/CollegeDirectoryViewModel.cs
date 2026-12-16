using System.Collections.Generic;
using SchoolProject.Models.Colleges;
using SchoolProject.Models.Lookups;

namespace SchoolProject.Models.Colleges
{
    public class CollegeDirectoryViewModel
    {
        public string CityName { get; set; } = "Bangalore";
        public string? SearchTerm { get; set; }
        public int? SelectedLocalityId { get; set; }
        public int TotalColleges { get; set; }
        public int CurrentPage { get; set; } = 1;
        public int TotalPages { get; set; }
        public List<College> Colleges { get; set; } = new();
        public List<Locality> Localities { get; set; } = new();
        public List<CollegeDirectoryCategoryViewModel> Categories { get; set; } = new();
    }

    public class CollegeDirectoryCategoryViewModel
    {
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        public string? CategorySlug { get; set; }
        public List<CollegeDirectoryCategoryLinkViewModel> Children { get; set; } = new();
    }

    public class CollegeDirectoryCategoryLinkViewModel
    {
        public string CategoryName { get; set; } = "";
        public string? CategorySlug { get; set; }
    }
}
