using System.Collections.Generic;

namespace SchoolProject.Models.Search
{
    public class SearchPageViewModel
    {
        public string Query { get; set; } = string.Empty;

        public long TotalResults { get; set; }

        public int CollegeCount { get; set; }

        public int CourseCount { get; set; }

        public int SchoolCount { get; set; }

        public List<SearchResultViewModel> Results { get; set; } = new();
    }
}