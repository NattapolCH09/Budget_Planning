using Budget.Tips.Presentation.Models;

namespace Budget.Tips.Presentation.Services;

public sealed class DefaultMenuProvider : IMenuProvider
{
    public IEnumerable<MenuItem> GetMenu(string position)
    {
        var items = new List<MenuItem>
    {
        // ===== MAIN =====
        new(
            Title: "Dashboard",
            Path: "/",
            Icon: "fa-solid fa-gauge",
            Section: "เมนูหลัก"
        ),

        // ===== BUDGET =====
        //new(
        //    Title: "จัดการงบประมาณ",
        //    Path: "/Budget",
        //    Icon: "fa-solid fa-wallet",
        //    Section: "งบประมาณ"
        //),

        //new(
        //    Title: "จัดการงบประมาณ_1",
        //    Path: "/Budget_1",
        //    Icon: "fa-solid fa-wallet"
        //),

        new(
            Title: "จัดการงบประมาณ",
            Path: "/Budget",
            Icon: "fa-solid fa-wallet",
            HasDividerAfter: true
        ),

        // ===== REPORT =====
        new(
            Title: "สร้างรายงาน",
            Path: "/Report",
            Icon: "fa-solid fa-chart-line",
            Section: "รายงาน",
            VisibilityGroup: "reports"
        ),

        // ===== SYSTEM =====
        new(
            Title: "จัดการระบบ",
            Path: "/Settings",
            Icon: "fa-solid fa-gear",
            Section: "ระบบ",
            VisibilityGroup: "settings"
        ),
    };

        switch (position)
        {
            case "Admin":
                items.Add(new MenuItem(
                    Title: "Admin Panel",
                    Path: "/Admin",
                    Icon: "fa-solid fa-shield-halved",
                    Section: "ระบบ"
                ));
                break;

            case "IT":
                items.Add(new MenuItem(
                    Title: "Developer",
                    Path: "/Dev",
                    Icon: "fa-solid fa-code",
                    Section: "Developer"
                ));
                break;
        }

        return items;
    }
}
