namespace Budget.Tips.Presentation.Models.Departments
{
    public sealed class DepartmentAdjustViewModel
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        public int? CreatedYearBE { get; set; } // พ.ศ.
        public string Status { get; set; } = "Active";

        // Mapping
        public string RelationType { get; set; } = "New"; // New, RenamedFrom, SplitFrom, MergedFrom
        public List<int>? SourceDepartmentIds { get; set; }

        // สำหรับ dropdown ต้นทาง
        public IEnumerable<(int Value, string Text)>? SourceDepartmentOptions { get; set; }

        public string? Remark { get; set; }
    }
}
