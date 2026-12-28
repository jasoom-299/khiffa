using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;

namespace Khiffa
{
    public static class Catalog
    {
        const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        static RegOp U(string p, string n, object v, object d, bool ok = false) { return new RegOp("HKCU", p, n, v, d, ok); }
        static RegOp M(string p, string n, object v, object d, bool ok = false) { return new RegOp("HKLM", p, n, v, d, ok); }
        static Func<List<Op>> L(params Op[] o) { return () => o.ToList(); }

        public static IEnumerable<NetworkInterface> ActiveNics()
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                && (n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && g.Address.ToString() != "0.0.0.0"));
        }

        public static readonly List<Tweak> All = new List<Tweak>
        {
            // ---- FPS ----
            new Tweak { Id="game_dvr", Goal=Goal.Fps, Effect=Effect.Clear, Title="وقف التسجيل بالخلفية", Tech="Game DVR",
                Desc="ويندوز يقدر يسجل لعبك بالخلفية وياخذ من الكرت والمعالج. هذا يوقفه.",
                Note="تسجيل المقاطع من Xbox Game Bar يوقف. أوبي إس ونفيديا ما يتأثرون.",
                Make=L(U(@"System\GameConfigStore","GameDVR_Enabled",0,1), U(@"Software\Microsoft\Windows\CurrentVersion\GameDVR","AppCaptureEnabled",0,null)) },
            new Tweak { Id="game_mode", Goal=Goal.Fps, Effect=Effect.Small, Title="وضع الألعاب", Tech="Game Mode",
                Desc="يعطي اللعبة الأولوية ويمنع تحديثات ويندوز وهي شغالة.",
                Make=L(U(@"Software\Microsoft\GameBar","AutoGameModeEnabled",1,null,true), U(@"Software\Microsoft\GameBar","AllowAutoGameMode",1,null,true)) },
            new Tweak { Id="power_plan", Goal=Goal.Fps, Effect=Effect.Depends, Title="خطة طاقة بأقصى أداء", Tech="Ultimate Performance",
                Desc="المعالج يبقى على تردد عالي بدل ما ينزل ويرجع. تفيد أكثر إذا كان عندك تقطيع.",
                Note="تزيد استهلاك الكهرباء والحرارة. ما ننصح فيها للابتوب على البطارية، ولا لمعالجات 7950X3D و9950X3D وأخواتها لأنها تعتمد على الخطة المتوازنة.",
                Rec=() => !Sys.Laptop && !Sys.DualX3D, Make=L(new PlanOp()) },
            new Tweak { Id="hags", Goal=Goal.Fps, Effect=Effect.Depends, Need=Need.Restart, Title="جدولة الكرت بالهاردوير", Tech="HAGS",
                Desc="الكرت يدير ذاكرته بنفسه. لازم تكون شغالة عشان يشتغل DLSS Frame Generation.",
                Note="يفرق من لعبة للعبة. إذا حسيت بتقطيع بعدها، طفها.",
                Rec=() => Sys.ModernGpu, Show=() => Sys.Build >= 19041, Make=L(M(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers","HwSchMode",2,1)) },
            new Tweak { Id="power_throttle", Goal=Goal.Fps, Effect=Effect.Depends, Need=Need.Restart, Title="لا تخنق البرامج لتوفير الطاقة", Tech="Power Throttling",
                Desc="ويندوز يبطئ البرامج اللي بالخلفية عشان البطارية. هذا يوقف الخنق.",
                Note="يفيد اللي يبث أو يسجل وهو يلعب. على اللابتوب البطارية تخلص أسرع.",
                Rec=() => false, Make=L(M(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling","PowerThrottlingOff",1,null)) },

            // ---- Light ----
            new Tweak { Id="animations", Goal=Goal.Light, Effect=Effect.Clear, Need=Need.Explorer, Live=true, Title="بدون حركات النوافذ", Tech="Animations",
                Desc="النوافذ تفتح وتسكر على طول بدون أنيميشن. أكثر شي تحس فيه بالخفة.",
                Make=L(U(@"Control Panel\Desktop\WindowMetrics","MinAnimate","0","1"), U(Adv,"TaskbarAnimations",0,1)) },
            new Tweak { Id="transparency", Goal=Goal.Light, Effect=Effect.Small, Live=true, Title="بدون شفافية", Tech="Transparency",
                Desc="يشيل التأثير الزجاجي من القوائم وشريط المهام. يخفف على الكروت الضعيفة والمدمجة.",
                Make=L(U(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",0,1)) },
            new Tweak { Id="menu_delay", Goal=Goal.Light, Effect=Effect.Clear, Live=true, Title="القوائم تفتح أسرع", Tech="MenuShowDelay",
                Desc="القوائم الفرعية تنتظر 400 جزء من الثانية قبل ما تفتح. نخليها 100.",
                Make=L(U(@"Control Panel\Desktop","MenuShowDelay","100","400")) },
            new Tweak { Id="web_search", Goal=Goal.Light, Effect=Effect.Clear, Need=Need.Explorer, Title="بحث ابدأ بدون نتائج الإنترنت", Tech="Bing Search",
                Desc="البحث يطلع لك برامجك وملفاتك على طول بدون ما ينتظر Bing.",
                Make=L(U(@"Software\Policies\Microsoft\Windows\Explorer","DisableSearchBoxSuggestions",1,null), U(@"Software\Microsoft\Windows\CurrentVersion\Search","BingSearchEnabled",0,null)) },
            new Tweak { Id="widgets", Goal=Goal.Light, Effect=Effect.Small, Need=Need.Explorer, Title="وقف الودجت والأخبار", Tech="Widgets",
                Desc="تشتغل بالخلفية وتاخذ رام حتى لو ما تفتحها.",
                Make=() => new List<Op> { Sys.Win11 ? M(@"SOFTWARE\Policies\Microsoft\Dsh","AllowNewsAndInterests",0,null) : M(@"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds","EnableFeeds",0,null) } },
            new Tweak { Id="edge_bg", Goal=Goal.Light, Effect=Effect.Small, Title="Edge ما يشتغل من نفسه", Tech="Startup Boost",
                Desc="المتصفح يجهز نفسه مع الإقلاع ويبقى بعد ما تسكره. هذا يوقف الاثنين.",
                Note="بيطلع لك في إعدادات Edge إن فيه إعداد مدار. هذا طبيعي.",
                Make=L(M(@"SOFTWARE\Policies\Microsoft\Edge","StartupBoostEnabled",0,null), M(@"SOFTWARE\Policies\Microsoft\Edge","BackgroundModeEnabled",0,null)) },
            new Tweak { Id="startup_delay", Goal=Goal.Light, Effect=Effect.Small, Title="برامج الإقلاع تبدأ على طول", Tech="StartupDelayInMSec",
                Desc="ويندوز يأخر برامج الإقلاع شوي بعد الدخول. هذا يشيل التأخير.",
                Note="يفيد إذا عندك SSD وبرامج إقلاع قليلة.",
                Make=L(U(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize","StartupDelayInMSec",0,null)) },
            new Tweak { Id="folder_type", Goal=Goal.Light, Effect=Effect.Depends, Need=Need.Explorer, Title="المجلدات تفتح بدون تخمين", Tech="Folder Type Discovery",
                Desc="ويندوز يفحص محتوى كل مجلد عشان يختار شكله، وهذا يبطئ المجلدات الكبيرة مثل التنزيلات.",
                Note="يأثر على المجلدات اللي ما فتحتها من قبل.",
                Make=L(U(@"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags\AllFolders\Shell","FolderType","NotSpecified",null)) },
            new Tweak { Id="classic_menu", Goal=Goal.Light, Effect=Effect.Clear, Need=Need.Explorer, Title="قائمة الزر اليمين الكاملة", Tech="Classic Context Menu",
                Desc="ترجع القائمة القديمة بكل الخيارات، بدون ما تضغط «إظهار المزيد».",
                Rec=() => false, Show=() => Sys.Win11,
                Make=L(new RegOp("HKCU",@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32","","",null){ PruneTop=@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}" }) },
            new Tweak { Id="end_task", Goal=Goal.Light, Effect=Effect.Clear, Title="إنهاء البرنامج من شريط المهام", Tech="End Task",
                Desc="يضيف «إنهاء المهمة» لقائمة الزر اليمين على أي برنامج معلق.",
                Rec=() => false, Show=() => Sys.Build >= 22631, Make=L(U(Adv+@"\TaskbarDeveloperSettings","TaskbarEndTask",1,null)) },
            new Tweak { Id="bg_apps", Goal=Goal.Light, Effect=Effect.Depends, Need=Need.Restart, Title="تطبيقات المتجر ما تشتغل بالخلفية", Tech="Background Apps",
                Desc="يمنع تطبيقات متجر مايكروسوفت من العمل وهي مسكرة.",
                Note="إشعارات التطبيقات اللي من المتجر ممكن توقف، مثل واتساب.",
                Rec=() => false, Make=L(M(@"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy","LetAppsRunInBackground",2,null)) },
            new Tweak { Id="fast_startup", Goal=Goal.Light, Effect=Effect.Depends, Title="إغلاق كامل للجهاز", Tech="Fast Startup",
                Desc="الإغلاق العادي ما يصفر ويندوز. هذا يخلي كل إغلاق يبدأ من جديد، ويحل مشاكل التعليق بعد أيام تشغيل.",
                Note="الإقلاع ياخذ كم ثانية زيادة.",
                Rec=() => false, Make=L(M(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power","HiberbootEnabled",0,1)) },
            new Tweak { Id="hibernate", Goal=Goal.Light, Effect=Effect.Clear, Title="وقف السبات وفضي مساحته", Tech="Hibernation",
                Desc="يمسح ملف hiberfil.sys اللي حجمه عدة قيقات على حسب الرام.",
                Note="خيار السبات والإقلاع السريع يوقفون. لا تستخدمه على لابتوب.",
                Rec=() => false, Show=() => !Sys.Laptop, Make=L(new HiberOp()) },

            // ---- Input ----
            new Tweak { Id="windowed", Goal=Goal.Input, Effect=Effect.Clear, Title="تأخير أقل بوضع النافذة", Tech="Optimizations for windowed games",
                Desc="ألعاب DX10 وDX11 بوضع Borderless أو نافذة تستخدم طريقة عرض أحدث وتأخيرها أقل.",
                Note="سكر اللعبة وافتحها عشان يشتغل. ما يفرق مع Fullscreen الحقيقي.",
                Show=() => Sys.Win11, Make=L(new FlagOp("SwapEffectUpgradeEnable","1")) },
            new Tweak { Id="mouse_accel", Goal=Goal.Input, Effect=Effect.Clear, Live=true, Title="ماوس بدون تسارع", Tech="Enhance pointer precision",
                Desc="نفس حركة اليد تعطيك نفس المسافة كل مرة. أساسي لألعاب التصويب.",
                Note="بتحس الماوس تغير أول يوم. الألعاب اللي تستخدم Raw Input ما يفرق معها.",
                Make=L(U(@"Control Panel\Mouse","MouseSpeed","0","1"), U(@"Control Panel\Mouse","MouseThreshold1","0","6"), U(@"Control Panel\Mouse","MouseThreshold2","0","10")) },
            new Tweak { Id="sticky", Goal=Goal.Input, Effect=Effect.Clear, Live=true, Title="نافذة Shift ما تطلع وأنت تلعب", Tech="Sticky Keys",
                Desc="إذا ضغطت Shift خمس مرات تطلع لك نافذة وتطلعك من اللعبة. هذا يوقفها.",
                Make=L(U(@"Control Panel\Accessibility\StickyKeys","Flags","506","510"), U(@"Control Panel\Accessibility\ToggleKeys","Flags","58","62"), U(@"Control Panel\Accessibility\Keyboard Response","Flags","122","126")) },
            new Tweak { Id="key_delay", Goal=Goal.Input, Effect=Effect.Small, Live=true, Title="الكيبورد يكرر أسرع", Tech="KeyboardDelay",
                Desc="يقصر الانتظار قبل ما يبدأ الحرف يتكرر وأنت ضاغط عليه.",
                Note="يفيد بالكتابة والتنقل. الحركة داخل الألعاب ما تعتمد عليه.",
                Make=L(U(@"Control Panel\Keyboard","KeyboardDelay","0","1")) },

            // ---- Net ----
            new Tweak { Id="delivery", Goal=Goal.Net, Effect=Effect.Clear, Title="لا ترفع تحديثات ويندوز لغيرك", Tech="Delivery Optimization",
                Desc="ويندوز يقدر يستخدم نتك ويرسل التحديثات لأجهزة ثانية. هذا يوقف المشاركة.",
                Note="تحديثات ويندوز تكمل عادي من مايكروسوفت.",
                Make=L(M(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization","DODownloadMode",0,null)) },
            new Tweak { Id="nagle", Goal=Goal.Net, Effect=Effect.Depends, Need=Need.Restart, Title="إرسال الحزم الصغيرة على طول", Tech="Nagle / TCPNoDelay",
                Desc="يفيد بس الألعاب اللي تستخدم TCP، مثل بعض ألعاب MMO. أغلب ألعاب الشوتر تستخدم UDP وما تتأثر.",
                Note="ينطبق على كرت الشبكة المتصل الحين.",
                Rec=() => false,
                Make=() => ActiveNics().SelectMany(n => new Op[] {
                    M(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\"+n.Id,"TcpAckFrequency",1,null),
                    M(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\"+n.Id,"TCPNoDelay",1,null) }).ToList() },

            // ---- Privacy ----
            new Tweak { Id="suggestions", Goal=Goal.Privacy, Effect=Effect.Clear, Title="بدون إعلانات واقتراحات ويندوز", Tech="Content Delivery",
                Desc="يوقف الاقتراحات بقائمة ابدأ والإعدادات، ويمنع ويندوز ينزل تطبيقات بدون علمك.",
                Make=() => {
                    const string C = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    var l = new List<Op>();
                    foreach (var n in new[]{"SilentInstalledAppsEnabled","SystemPaneSuggestionsEnabled","SoftLandingEnabled","SubscribedContent-338388Enabled","SubscribedContent-338389Enabled","SubscribedContent-338393Enabled","SubscribedContent-353694Enabled","SubscribedContent-353696Enabled","SubscribedContent-310093Enabled"}) l.Add(U(C,n,0,1));
                    l.Add(U(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement","ScoobeSystemSettingEnabled",0,null));
                    if (Sys.Win11) l.Add(U(Adv,"Start_IrisRecommendations",0,null));
                    return l; } },
            new Tweak { Id="ad_id", Goal=Goal.Privacy, Effect=Effect.Clear, Title="بدون إعلانات مخصصة لك", Tech="Advertising ID",
                Desc="التطبيقات ما تقدر تستخدم رقمك الإعلاني، وويندوز ما يخصص لك من بيانات استخدامك.",
                Make=L(U(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo","Enabled",0,1), U(@"Software\Microsoft\Windows\CurrentVersion\Privacy","TailoredExperiencesWithDiagnosticDataEnabled",0,1)) },
            new Tweak { Id="telemetry", Goal=Goal.Privacy, Effect=Effect.Small, Title="أقل بيانات تروح لمايكروسوفت", Tech="Telemetry / DiagTrack",
                Desc="ينزل بيانات التشخيص للحد الأساسي ويوقف الخدمة اللي ترسلها.",
                Note="هذا للخصوصية، لا تتوقع منه FPS.",
                Make=L(M(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection","AllowTelemetry",1,null), new SvcOp("DiagTrack",4,2)) },
            new Tweak { Id="activity", Goal=Goal.Privacy, Effect=Effect.Small, Title="لا تسجل نشاطي", Tech="Activity History",
                Desc="ويندوز ما يحفظ ولا يرفع سجل البرامج والملفات اللي فتحتها.",
                Make=L(M(@"SOFTWARE\Policies\Microsoft\Windows\System","PublishUserActivities",0,null), M(@"SOFTWARE\Policies\Microsoft\Windows\System","UploadUserActivities",0,null)) },
            new Tweak { Id="recall", Goal=Goal.Privacy, Effect=Effect.Depends, Need=Need.Restart, Title="وقف لقطات Recall", Tech="Windows Recall",
                Desc="بأجهزة Copilot+\u200E ويندوز يصور الشاشة عشان تبحث فيها بعدين. هذا يمنع حفظ اللقطات.",
                Show=() => Sys.Build >= 26100, Make=L(M(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI","DisableAIDataAnalysis",1,null)) },
        };
        public static Tweak ById(string id) { return All.FirstOrDefault(t => t.Id == id); }

        // popular tweaks deliberately left out, and why
        public static readonly string[][] Myths =
        {
            new[]{"SystemResponsiveness وNetworkThrottlingIndex","موجودة بكل ملف تويكات تقريباً، وما تعطي فرق ينقاس على ويندوز الحديث."},
            new[]{"Win32PrioritySeparation","القيمة الأصلية تعطي اللعبة اللي قدامك الأولوية من الأساس."},
            new[]{"useplatformclock وHPET","ممكن تزيد التقطيع. مايكروسوفت حاطتها للتشخيص، مو للأداء."},
            new[]{"تعطيل SysMain وPrefetch","البرامج والألعاب تفتح أبطأ، وما يزيد الـ FPS."},
            new[]{"تعطيل ملف الصفحات (Pagefile)","ألعاب كثيرة تكرش أو تقطع بدونه حتى لو عندك رام كبيرة."},
            new[]{"تعطيل MPO","يفيد بس إذا عندك وميض بالشاشة. غير كذا يزيد التأخير."},
            new[]{"تعطيل Defender أو تحديثات ويندوز","تفتح جهازك للاختراق مقابل ولا شي تقريباً بالألعاب."},
            new[]{"تعطيل حمايات المعالج (Spectre)","خطر على جهازك، وفرقه بالألعاب ما ينحس."},
            new[]{"زيادة MouseDataQueueSize","ما لها أي علاقة بسرعة استجابة الماوس."},
        };
    }
}
