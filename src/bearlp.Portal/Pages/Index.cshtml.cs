using Microsoft.AspNetCore.Mvc.RazorPages;

namespace bearlp.Portal.Pages;

/// <summary>单页流程：选站点、队列、模板，填字段，预览，提交，查看作业。
/// 页面本身不渲染作业数据；所有读写都走同一套带权限校验的接口。</summary>
public sealed class IndexModel : PageModel
{
    public void OnGet()
    {
    }
}
