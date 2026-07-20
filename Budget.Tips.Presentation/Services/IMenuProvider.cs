using Budget.Tips.Presentation.Models;

namespace Budget.Tips.Presentation.Services;

public interface IMenuProvider
{
    IEnumerable<MenuItem> GetMenu(string position);
}
