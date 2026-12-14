using System;
using System.Collections.Generic;
using OpenSekai.App.Library;
using OpenSekai.Shared.Localization;
using UnityEngine;

namespace OpenSekai.App.UI
{
    /// <summary>The 商店's words and colors.</summary>
    internal static class ShopCopy
    {
        internal static string Title => L.T("商店");
        internal static string Subtitle => L.T("通关 Ranked 谱面、解锁成就可获得金币，用来兑换头像、主题和动态背景");
        internal static string Wallet => L.T("我的金币");
        internal static string Balance => L.T("金币余额");
        internal static string SpentTitle => L.T("金币支出");
        internal static string Owned => L.T("已拥有");
        internal static string History => L.T("兑换记录");
        internal static string Coming => L.T("即将上架");
        internal static string Exchange => L.T("兑换");
        internal static string NotEnough => L.T("金币不足");
        internal static string Use => L.T("使用");
        internal static string InUse => L.T("使用中");
        internal static string StopUsing => L.T("换回默认");

        /// <summary>On a background's picture while the stage plays there.</summary>
        internal static string LivePreview => L.T("实时预览");

        /// <summary>The tabs, in <see cref="ShopCategory"/> order.</summary>
        internal static string[] CategoryNames => new[] { L.T("全部"), L.T("头像"), L.T("主题"), L.T("动态背景") };

        /// <summary>Owned, as on the other pages' 已下载.</summary>
        internal static Color32 OwnedTint => LibraryTheme.Colors.Success;

        internal static string Name(ShopCategory category) => category switch
        {
            ShopCategory.Avatar => L.T("头像"),
            ShopCategory.Theme => L.T("主题"),
            ShopCategory.Background => L.T("动态背景"),
            _ => L.T("全部")
        };

        /// <summary>Each kind keeps one brand color: its tag, its empty shelf and its glyph in the history.</summary>
        internal static Color32 Tint(ShopCategory category)
        {
            switch (category)
            {
                case ShopCategory.Avatar: return HomeTheme.Colors.Violet;
                case ShopCategory.Theme: return HomeTheme.Colors.Rose;
                case ShopCategory.Background: return HomeTheme.Colors.Periwinkle;
                default: return HomeTheme.Colors.Gold;
            }
        }

        /// <summary>What a kind is for, on its empty shelf.</summary>
        internal static string Pitch(ShopCategory category)
        {
            switch (category)
            {
                case ShopCategory.Avatar: return L.T("新的头像，在首页和个人信息页展示");
                case ShopCategory.Theme: return L.T("换一套界面的配色；有几套连卡片和按钮的形状也一起换");
                case ShopCategory.Background: return L.T("游玩时铺在轨道后面的背景画面");
                default: return L.T("头像、主题和动态背景");
            }
        }

        /// <summary>Where a bought item is used, under its picture in the exchange card.</summary>
        internal static string Usage(ShopCategory category, bool owned)
        {
            if (category == ShopCategory.Avatar)
                return owned ? L.T("在「编辑资料」中选择并保存") : L.T("兑换后可在「编辑资料」中使用");
            return owned ? null : L.T("兑换后可在这里使用");
        }

        /// <summary>The draw a kind's empty shelf and history glyph use until it has goods of its own.</summary>
        internal static Color32[] SamplePalette(ShopCategory category)
        {
            switch (category)
            {
                case ShopCategory.Theme:
                    return new[] { HomeTheme.Colors.Rose, HomeTheme.Colors.Violet, HomeTheme.Colors.Gold };
                case ShopCategory.Background:
                    return new[] { HomeTheme.Colors.Periwinkle, HomeTheme.Colors.Violet, HomeTheme.Colors.Rose };
                default:
                    return new[] { HomeTheme.Colors.Violet };
            }
        }

        /// <summary>The empty tab's line: everything is still to come, or this kind is.</summary>
        internal static string Empty(ShopCategory category) =>
            category == ShopCategory.All ? L.T("商品正在准备中，先攒一些金币吧") : L.T("{0}即将上架", Name(category));

        /// <summary>The name and a line about each avatar the 商店 sells, by avatar id.</summary>
        private static readonly Dictionary<string, (string Title, string Description)> _avatars =
            new Dictionary<string, (string Title, string Description)>(StringComparer.Ordinal)
            {
                ["note"] = (L.Mark("音符"), L.Mark("落在判定线上的一枚音符")),
                ["flick"] = (L.Mark("滑动"), L.Mark("向上划出的音符，带着两道箭头")),
                ["hexagon"] = (L.Mark("六边形"), L.Mark("大小相套的两层六边形")),
                ["diamond"] = (L.Mark("菱形"), L.Mark("菱形框里嵌着一颗方钻")),
                ["halo"] = (L.Mark("光环"), L.Mark("三圈由内向外渐淡的光环")),
                ["orbit"] = (L.Mark("轨道"), L.Mark("绕着星球运行的一颗小卫星")),
                ["headphones"] = (L.Mark("耳机"), L.Mark("软垫头梁和两只耳罩，声波从两侧漫出")),
                ["microphone"] = (L.Mark("麦克风"), L.Mark("聚光灯下的舞台话筒，网罩上一道高光")),
                ["metronome"] = (L.Mark("节拍器"), L.Mark("摆杆甩到一侧的节拍器，刻度一格一格")),
                ["cassette"] = (L.Mark("磁带"), L.Mark("贴着标签的盒式磁带，磁带大半绕在一边")),
                ["penlights"] = (L.Mark("应援棒"), L.Mark("两支交叉的应援棒，光晕连成一片")),
                ["snare_drum"] = (L.Mark("小军鼓"), L.Mark("鼓面紧绷的小军鼓，两根鼓棒交叉落下")),
                ["star_crown"] = (L.Mark("星冠"), L.Mark("顶上一颗星的王冠，宝石轮流闪光")),
                ["crystal_note"] = (L.Mark("水晶音符"), L.Mark("水晶切成的双音符，光沿棱边流过，从另一头散成彩虹")),
                ["galaxy_record"] = (L.Mark("银河唱片"), L.Mark("旋臂当作音轨的唱片，在唱臂下缓缓转动")),
                ["corona"] = (L.Mark("日冕"), L.Mark("日食时的日冕，日珥跳动，边缘的钻石环一闪一闪")),
                ["star_whale"] = (L.Mark("星鲸"), L.Mark("背上缀着星座的鲸，喷出的是星星")),
                ["phoenix_feather"] = (L.Mark("凤羽"), L.Mark("从深红渐变到金色的凤凰羽毛，余烬向上飘散"))
            };

        /// <summary>What the 商店 calls the avatar <paramref name="avatarId"/>, and a line about it; its id when it sells no such avatar.</summary>
        internal static (string Title, string Description) Avatar(string avatarId) =>
            avatarId != null && _avatars.TryGetValue(avatarId, out var copy) ? (L.T(copy.Title), L.T(copy.Description)) : (avatarId, string.Empty);

        /// <summary>The name of each theme the 商店 sells and a line about it, by theme id.</summary>
        internal static (string Title, string Description) Theme(string themeId)
        {
            switch (themeId)
            {
                case Sekai.UiThemes.SAKURA: return (L.T("樱霞"), L.T("梅红的底色配樱粉的强调色，像傍晚的花枝"));
                case Sekai.UiThemes.MINT: return (L.T("薄荷"), L.T("青绿的底色配薄荷色的强调色，清爽安静"));
                case Sekai.UiThemes.AMBER: return (L.T("琥珀"), L.T("暖棕的底色配琥珀色的光，像一盏旧台灯"));
                case Sekai.UiThemes.ABYSS: return (L.T("深海"), L.T("更浓的蓝，强调色是浅水处的青"));
                case Sekai.UiThemes.DUSK: return (L.T("暮紫"), L.T("入夜前的紫，强调色是淡淡的薰衣草色"));
                case Sekai.UiThemes.CRIMSON: return (L.T("绯红"), L.T("深红的底色配珊瑚红的强调色"));
                case Sekai.UiThemes.GRAPHITE: return (L.T("石墨"), L.T("几乎不带颜色的灰，强调色是银白"));
                case Sekai.UiThemes.MIDNIGHT: return (L.T("极夜"), L.T("接近纯黑的底色配冰蓝的强调色"));
                case Sekai.UiThemes.FACET: return (L.T("切面"), L.T("连形状一起换：卡片和按钮的角一刀切平，配钢青色"));
                case Sekai.UiThemes.BLOCK: return (L.T("方块"), L.T("连形状一起换：几乎没有圆角的方块和加粗的描边，灰底配明黄"));
                case Sekai.UiThemes.TICKET: return (L.T("票根"), L.T("连形状一起换：四个角各咬掉一口，像一张票根，配暖色的纸面"));
                case Sekai.UiThemes.LEAF: return (L.T("叶片"), L.T("连形状一起换：左上和右下是大圆角，另外两角近乎直角，配草木绿"));
                default: return (themeId, string.Empty);
            }
        }

        // The stages' colors beside the brand's: the ALL PERFECT prism of 棱镜回廊.
        private static readonly Color32 _prismPink = new Color32(255, 146, 214, 255);
        private static readonly Color32 _prismViolet = new Color32(186, 158, 255, 255);
        private static readonly Color32 _prismCyan = new Color32(112, 224, 255, 255);

        /// <summary>The name of each stage the 商店 sells, a line about it and the colors its picture is drawn in, by stage id.</summary>
        internal static (string Title, string Description, Color32[] Palette) Background(string stageId)
        {
            // A stage is drawn in its own colors whatever theme is on, so its picture takes the default ones.
            OpenSekai.Shared.UI.UiPalette brand = OpenSekai.Shared.UI.UiPalette.Default;
            Color32 periwinkle = brand.Periwinkle, violet = brand.Violet, rose = brand.Rose;
            switch (stageId)
            {
                case Sekai.LiveStages.DEEP_SPACE:
                    return (L.T("深空巡航"), L.T("星点从轨道尽头流向四周，远处一颗带环的行星，卫星绕着它慢慢转"), new[] { periwinkle, violet, violet });
                case Sekai.LiveStages.AURORA_PLAIN:
                    return (L.T("极光平原"), L.T("轨道两侧的网格向你滚来，极光在远处缓缓飘动"), new[] { periwinkle, violet, rose });
                case Sekai.LiveStages.ORBIT_TUNNEL:
                    return (L.T("星轨隧道"), L.T("一圈圈带着卫星的轨道环从尽头迎面而来，掠过屏幕边缘"), new[] { periwinkle, violet, periwinkle });
                case Sekai.LiveStages.PRISM_CORRIDOR:
                    return (L.T("棱镜回廊"), L.T("方框与菱形框交替的走廊，每一框都带着 ALL PERFECT 的棱镜色"), new[] { _prismViolet, _prismPink, _prismCyan });
                default:
                    return (stageId, string.Empty, new[] { periwinkle });
            }
        }

        internal static string NowUsing(ShopItem item) => L.T("正在使用「{0}」", item.Title);

        internal static string BackToDefault => L.T("已换回默认背景");

        internal static string ThemeBackToDefault => L.T("已换回默认主题");

        internal static string StageNotSaved => L.T("设置没有保存，请稍后再试");

        /// <summary>The purchase is saved, but the wallet could not be read back to show it.</summary>
        internal static string BoughtNotShown => L.T("兑换已保存，金币暂时读不出来，请稍后重新进入商店");

        /// <summary>Under the avatar picker, for an avatar still on sale.</summary>
        internal static string AvatarOnSale(int price) => L.N("需在商店用 {1} 金币兑换", "需在商店用 {1} 金币兑换", price, ProfileCopy.Number(price));

        /// <summary>One purchase per item: the same id on a retry, and the store says it is already there.</summary>
        internal static string TransactionId(ShopItem item) => "shop:" + item.Id;

        /// <summary>A count of coins, with the minus sign of the style guide when it is below zero.</summary>
        internal static string Coins(long value) => value < 0 ? "−" + ProfileCopy.Number(-value) : ProfileCopy.Number(value);

        internal static string Spent(int amount) => "−" + ProfileCopy.Coins(amount);

        internal static string Price(int price) => ProfileCopy.Number(price);

        internal static string Short(long missing) => L.N("还差 {1} 金币", "还差 {1} 金币", missing, ProfileCopy.Number(missing));

        internal static string HistoryEmpty => L.T("还没有兑换记录。\n通关 Ranked 谱面、解锁成就可获得金币");

        internal static string Bought(ShopItem item) => L.T("已兑换「{0}」", item.Title);

        internal static string BoughtWhen(DateTimeOffset when) => L.T("兑换于 {0}", HomeScreen.DescribeWhen(when));

        /// <summary>The count beside the tabs.</summary>
        internal static string OwnedCount(int owned, int total) => L.T("已拥有 {0} / {1}", owned, total);

        internal static string LoadError(Exception exception) =>
            exception is System.IO.InvalidDataException ? L.T("金币记录无法识别，请检查运行日志") : L.T("金币记录读取失败，请稍后重试");

        /// <param name="insufficient">The balance turned out to be too low after all (spent elsewhere meanwhile).</param>
        internal static string BuyError(Exception exception, bool insufficient) =>
            insufficient ? NotEnough : exception is InvalidOperationException ? L.T("现在还不能兑换，请稍后再试") : L.T("兑换没有保存，请稍后再试");
    }
}
