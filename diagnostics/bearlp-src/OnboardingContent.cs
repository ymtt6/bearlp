using System;
using System.Windows.Forms;

namespace bearlp
{
    internal static class OnboardingContent
    {
        internal static GuideStep Step(string title, string body, Func<Control[]> targets,
            bool wait = false, Func<bool> complete = null)
        { return new GuideStep { Title = UiText.Get(title), Body = UiText.Get(body), Targets = targets, WaitForAction = wait, Complete = complete }; }

        internal static void Home(Form owner, Control page, Action basic)
        {
            var step = Step(UiText.Get("想从哪里开始呢？"), UiText.Get("我来陪你完成第一张标签。\r\n\r\n想让另一台电脑出纸？选择远程打印。\r\n也可以先准备接收工位，或熟悉本地模板。"),
                () => new[] { OnboardingGuide.For(page, "workspaceRemote"), OnboardingGuide.For(page, "workspaceSettings") });
            step.ActionText = UiText.Get("向其他电脑打印 →");
            step.Action = () => RemotePrintDialog.ShowGuided(owner);
            step.SecondaryText = UiText.Get("配置这台接收工位");
            step.SecondaryAction = () => StationInterfaceSettingsDialog.ShowGuided(owner);
            step.AlternateText = UiText.Get("了解本地模板操作"); step.AlternateAction = basic;
            OnboardingGuide.Start(owner, "home", new[] { step });
        }

        internal static string RemotePreparation => UiText.Get("先找到连接打印机的那台电脑。\r\n让管理员在它的“设置 · 工位接口”中提供工位地址和 API Key。\r\n接收电脑还需要接收服务、打印驱动和模板。准备好后，我们再继续。");
        internal static string RemoteConnection => UiText.Get("把工位地址和 API Key 填到高亮处，再点“连接工位”。\r\n地址来自接收电脑的“网页与接口地址”。\r\n连接成功就会继续；指引不会保存密钥。");
        internal static string RemoteFields => UiText.Get("选好远端打印机和模板，再填写内容。\r\n第一次建议先打 1 份。\r\n这里用的是接收电脑上的模板，本机目录不会自动上传过去。");
        internal static string RemotePreview => UiText.Get("点一下“生成预览”，一起看看标签吧。\r\n核对文字、条码、尺寸和目标打印机。\r\n如果改了内容、份数或目标，记得重新生成预览。");
        internal static string RemoteSubmit => UiText.Get("最后再看一眼右侧标签、打印机和份数。\r\n确认无误后勾选确认，亲自点击“提交到远程工位”。\r\n小熊不会替你发单；队列接收后，还要请现场确认实际出纸。");
        internal static string RemoteResult => UiText.Get("原作业 ID 已经保留啦。\r\n如果超时或结果不明，先“查询原作业”并核对现场，再决定是否补打。\r\n查询只查看结果，不会重新发送标签。");
    }
}
