using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace bearlp
{
    // Deliberately excludes object names, text, fields, samples, images and file paths.
    internal sealed class CompanionLayout
    {
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public int Dpi { get; set; }
        public int TotalObjects { get; set; }
        public bool ObjectInspectionAvailable { get; set; }
        public CompanionObject[] Objects { get; set; }
        internal static CompanionLayout FromSpec(LabelSpec spec)
        {
            if (spec == null) return null;
            var items = spec.GenericLayout?.Objects ?? new GenericLabelObject[0];
            return new CompanionLayout { WidthMm = spec.LabelWidthMm, HeightMm = spec.LabelHeightMm,
                Dpi = spec.PreviewDpi, TotalObjects = items.Length, ObjectInspectionAvailable = spec.GenericLayout != null,
                Objects = items.Where(o => o != null && o.Printable).Take(60).Select(o => new CompanionObject {
                    Kind = o.Type.ToString(), X = o.LeftMm + spec.OffsetXMm, Y = o.TopMm + spec.OffsetYMm,
                    Width = o.WidthMm, Height = o.HeightMm, FontPt = o.Type == GenericObjectType.Text ? o.FontSizePt : 0,
                    Rotation = o.RotationDegrees, Locked = o.Locked, Conditional = !string.IsNullOrEmpty(o.VisibleWhenField)
                }).ToArray() };
        }
        internal string Describe() { return new JavaScriptSerializer().Serialize(this); }
    }

    internal sealed class CompanionObject
    {
        public string Kind { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double FontPt { get; set; }
        public int Rotation { get; set; }
        public bool Locked { get; set; }
        public bool Conditional { get; set; }
    }

    internal static class AiCompanionKnowledge
    {
        private static readonly string[] Sayings = {
            UiText.Get("我把今天的灵感藏进蜂蜜罐了，打开看看？"),
            UiText.Get("熊掌已经擦干净啦，随时准备帮你扶正标签。"),
            UiText.Get("刚刚数了一遍条码，差点把自己数成一罐蜂蜜。"),
            UiText.Get("我的耳朵收到一条消息：认真工作的你该伸个懒腰啦。"),
            UiText.Get("如果标签有味道，我猜这一张是蜂蜜吐司味。"),
            UiText.Get("今天不冬眠，今天陪你把小小标签做漂亮。"),
            UiText.Get("我正在练习隐身术……好吧，耳朵又露出来了。"),
            UiText.Get("熊熊巡逻完毕！没有偷吃你的二维码。"),
            UiText.Get("纸张边缘不是悬崖，不过小熊还是喜欢留一点空隙。"),
            UiText.Get("脑袋里有一朵云，云里有一只想吃蜂蜜的熊。"),
            UiText.Get("忙归忙，肩膀放松一下。我替你盯着这罐灵感。"),
            UiText.Get("今天的熊掌幸运数字是：再检查一下打印份数。"),
            UiText.Get("我想给每个像素发一粒糖，结果口袋装不下了。"),
            UiText.Get("你负责灵感，我负责在旁边小小地可爱一下。"),
            UiText.Get("咕噜。不是报错，是小熊的肚子在申请下午茶。"),
            UiText.Get("我已经把歪歪扭扭的梦排整齐了，下一站是标签！")
        };
        internal static int SayingCount => Sayings.Length;
        internal static string Saying(int index) { return Sayings[(index % Sayings.Length + Sayings.Length) % Sayings.Length]; }

        internal static string ActivitySaying(string kind, int index)
        {
            string[] choices;
            switch (kind) {
                case "edit": choices = new[] { UiText.Get("你慢慢调整，我用熊掌给灵感加一点蜂蜜。"), UiText.Get("小小挪一挪，灵感就探出耳朵啦。熊熊陪你试。"), UiText.Get("这一笔认真，下一笔也可爱。我在旁边安静陪你。") }; break;
                case "save": choices = new[] { UiText.Get("给灵感留个窝吧，记得看看保存结果。熊掌比心！"), UiText.Get("蜂蜜罐有盖子，好点子也要记得保存呀。"), UiText.Get("我把好点子抱紧啦，文件有没有保存好，还要请你看一眼。") }; break;
                case "undo": choices = new[] { UiText.Get("试试再改改也没关系，熊走路偶尔也会倒着挪两步。"), UiText.Get("灵感可以拐弯，小熊陪你慢慢找喜欢的样子。"), UiText.Get("退一步看看，再向前挪挪。我的熊掌很有耐心。") }; break;
                default: choices = new[] { UiText.Get("我在这儿呢！你忙着做标签，我忙着偷偷可爱。"), UiText.Get("熊熊跟上啦，今天的灵感闻起来像蜂蜜。"), UiText.Get("刚刚有个小点子从我的耳朵里探出头。慢慢来呀。") }; break;
            }
            return choices[(index % choices.Length + choices.Length) % choices.Length];
        }

        internal static string LayoutAdvice(CompanionLayout layout)
        {
            if (layout == null) return UiText.Get("先打开一个模板，再问我“检查排版”。我能看看尺寸、文字字号和对象位置。");
            if (!layout.ObjectInspectionAvailable) return UiText.Get("当前是固定版式，我只获取到了纸张尺寸，还不能逐对象检查排版。请结合预览核对；转为通用版式后，可以检查对象位置与字号。");
            var objects = layout.Objects ?? new CompanionObject[0];
            if (objects.Length == 0) return UiText.Get("当前模板还没有可检查的打印对象。可以先添加文字、条码或图片，再让我看看排版。");
            if (objects.Any(o => !o.Conditional && (o.X < 0 || o.Y < 0 || (o.Rotation == 0 &&
                ((o.Width > 0 && o.X + o.Width > layout.WidthMm + .05) || (o.Height > 0 && o.Y + o.Height > layout.HeightMm + .05))))))
                return UiText.Get("有对象的设计框可能伸出标签边缘。可以检查坐标、宽高和纸张尺寸；旋转、文字实际墨迹及条件显示仍以预览和正式校验为准。熊掌先不替你移动它。");
            if (objects.Any(o => o.Kind == "Text" && o.FontPt > 0 && o.FontPt < 6))
                return UiText.Get("有文字小于 6pt，实物上可能不容易看清。可以尝试增大字号或调整留白；最终请按实际打印机和耗材试打查看。");
            var texts = objects.Where(o => o.Kind == "Text" && !o.Conditional && o.Rotation == 0).ToArray();
            if (texts.Length >= 3) {
                var xs = texts.Select(o => o.X).OrderBy(x => x).ToArray();
                for (int i = 0; i + 2 < xs.Length; i++)
                    if (xs[i + 2] - xs[i] > .15 && xs[i + 2] - xs[i] < 1.2)
                        return UiText.Get("几段文字的左边缘很接近，可以考虑用“左对齐”让它们更整齐。若这是刻意的缩进，就保留你的设计。");
            }
            return UiText.Get("从当前设计框看，暂时没有发现明显越界或过小字号。可以继续核对对齐和留白；条码静区、实际文字是否截断及扫码质量还需要预览和实物确认。");
        }

        internal static string Reply(string question, CompanionLayout layout)
        {
            string text = (question ?? "").Trim().ToLowerInvariant();
            if ((text.Contains("排版") || text.Contains("layout")) || (text.Contains("对齐") || text.Contains("align")) || (text.Contains("重叠") || text.Contains("overlap")) || (text.Contains("检查") || text.Contains("check")) || (text.Contains("建议") || text.Contains("advice") || text.Contains("suggestion"))) return LayoutAdvice(layout);
            if ((text.Contains("字号") || text.Contains("font")) || (text.Contains("文字") || text.Contains("text")) || (text.Contains("换行") || text.Contains("wrap")))
                return UiText.Get("在版式编辑里选中文字，再到属性调整字号、宽高和换行。内容较长时先试换行或扩大区域；字体缩得太小会不易阅读。锁定对象需先解锁才能修改。");
            if ((text.Contains("条码") || text.Contains("barcode")) || (text.Contains("二维码") || text.Contains("qr")) || (text.Contains("扫码") || text.Contains("scan")))
                return UiText.Get("条码四周要留出干净的静区，别让文字或边框贴上去。需要调整时尽量保留模块比例；预览清楚不代表实物一定可扫，最后用实际设备试打一张。");
            if ((text.Contains("批量") || text.Contains("batch")) || text.Contains("excel") || text.Contains("csv"))
                return UiText.Get("在业务数据中打开“Excel/CSV 批量…”，导入后核对字段映射和份数列，再点“校验整批并预览”。编号请按文本保存，避免丢失前导零。");
            if ((text.Contains("保存") || text.Contains("save")) || (text.Contains("撤销") || text.Contains("undo") || text.Contains("redo")) || (text.Contains("草稿") || text.Contains("draft")))
                return UiText.Get("修改模板后点“保存”或“另存为”。版式操作可以撤销；意外退出后可查看“恢复草稿”。我只提建议，不会替你保存、改模板或发送打印。");
            if ((text.Contains("接口") || text.Contains("endpoint")) || text.Contains("api") || (text.Contains("联网") || text.Contains("online")) || (text.Contains("模型") || text.Contains("model")))
                return UiText.Get("打开“AI 伙伴 → AI API 接口设置”，自行填写兼容 Chat Completions 的地址、模型和密钥并启用在线 AI。未启用时我是本地简单问答小熊；定时熊语一直在本地生成，不消耗 API。");
            if ((text.Contains("移动") || text.Contains("move")) || (text.Contains("拖") || text.Contains("drag")) || (text.Contains("隐藏") || text.Contains("hide")) || (text.Contains("关闭") || text.Contains("close")))
                return UiText.Get("按住小熊拖动就能换位置，轻轻点击会打开聊天。设置页可以隐藏小熊、重置位置，也能关闭定时熊语或调整间隔。");
            if ((text.Contains("打印") || text.Contains("print")) || (text.Contains("纸张") || text.Contains("paper")) || (text.Contains("纸型") || text.Contains("media")))
                return UiText.Get("打印前核对目标打印机、纸型、方向和份数。偏移可到“打印机中心”查看校准；打印队列接收不等于实物出纸，结果不明时先核对原作业再决定补打。");
            if ((text.Contains("蜂蜜") || text.Contains("honey")) || (text.Contains("熊") || text.Contains("bear")) || (text.Contains("可爱") || text.Contains("cute")) || (text.Contains("笑话") || text.Contains("joke"))) return Saying(text.Length);
            if ((text.Contains("你好") || text.Contains("hi there")) || text.Contains("hello") || (text.Contains("在吗") || text.Contains("are you there")))
                return UiText.Get("在呀！我是陪你做标签的小熊。可以问我“检查排版”“文字怎么换行”“怎样批量打印”，或者请我讲一句熊话。");
            if ((text.Contains("谢谢") || text.Contains("thank"))) return UiText.Get("熊掌比心！愿你今天的标签整整齐齐，蜂蜜也刚好够甜。");
            return UiText.Get("我现在能做本地简单问答：排版建议、文字、条码、批量导入、保存和打印设置。你可以问得具体一点；需要更自由的对话，可以在“AI API 接口设置”里自行启用在线 AI。");
        }
    }
}
