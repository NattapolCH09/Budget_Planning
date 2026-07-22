namespace Budget.Tips.Presentation.Models.Departments
{
    public sealed class DepartmentAdjustViewModel
    {
        public int Id { get; set; }
        public string? Code { get; set; }
        public string? Name { get; set; }
        /// <summary>พ.ศ.</summary>
        public int? CreatedYearBE { get; set; }
        public string Status { get; set; } = "Active";

        /// <summary>New, RenamedFrom, SplitFrom, MergedFrom.</summary>
        public string RelationType { get; set; } = "New";
        public List<int>? SourceDepartmentIds { get; set; }

        /// <summary>สำหรับ dropdown ต้นทาง.</summary>
        public IEnumerable<(int Value, string Text)>? SourceDepartmentOptions { get; set; }

        public string? Remark { get; set; }
    }
}
