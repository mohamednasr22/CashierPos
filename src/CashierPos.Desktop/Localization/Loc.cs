using System.ComponentModel;
using System.Globalization;

namespace CashierPos.Desktop.Localization;

/// <summary>
/// UI text in Arabic and English. XAML binds to <c>Loc.Instance[Key]</c>; switching <see cref="Culture"/> refreshes every
/// binding and flips the layout to right-to-left for Arabic. Add a language by adding a column to <see cref="Texts"/>.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    private string culture = "ar";

    public string Culture
    {
        get => culture;
        set
        {
            var next = value is "en" ? "en" : "ar";
            if (next == culture) return;
            culture = next;
            Apply();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRightToLeft)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        }
    }

    public bool IsRightToLeft => culture == "ar";

    public string this[string key] => T(key);

    public static string T(string key)
    {
        if (!Texts.TryGetValue(key, out var pair)) return key;
        return Instance.culture == "ar" ? pair.Ar : pair.En;
    }

    public static string F(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);

    public void Apply()
    {
        var info = CultureInfo.GetCultureInfo(culture == "ar" ? "ar-EG" : "en-US");
        CultureInfo.DefaultThreadCurrentCulture = info;
        CultureInfo.DefaultThreadCurrentUICulture = info;
        CultureInfo.CurrentCulture = info;
        CultureInfo.CurrentUICulture = info;
    }

    private static readonly Dictionary<string, (string En, string Ar)> Texts = new()
    {
        ["App.Title"] = ("CashierPos Terminal", "نقطة البيع - الكاشير"),
        ["Common.Ok"] = ("OK", "موافق"),
        ["Common.Cancel"] = ("Cancel", "إلغاء"),
        ["Common.Save"] = ("Save", "حفظ"),
        ["Common.Close"] = ("Close", "إغلاق"),
        ["Common.Yes"] = ("Yes", "نعم"),
        ["Common.No"] = ("No", "لا"),
        ["Common.Error"] = ("Error", "خطأ"),
        ["Common.Language"] = ("العربية", "English"),

        ["Setup.Title"] = ("Terminal setup", "إعداد الجهاز"),
        ["Setup.ServerUrl"] = ("Server address", "عنوان السيرفر"),
        ["Setup.TerminalCode"] = ("Terminal code (unique per till, e.g. D01)", "كود الجهاز (مختلف لكل كاشير، مثل D01)"),
        ["Setup.ReceiptPrinter"] = ("Receipt printer (empty = Windows default)", "طابعة الإيصالات (فارغ = الطابعة الافتراضية)"),
        ["Setup.KitchenPrinter"] = ("Kitchen printer (empty = receipt printer)", "طابعة المطبخ (فارغ = طابعة الإيصالات)"),
        ["Setup.Test"] = ("Test connection", "اختبار الاتصال"),
        ["Setup.Ok"] = ("Server reachable.", "تم الاتصال بالسيرفر."),
        ["Setup.Invalid"] = ("Enter a valid server address and terminal code.", "أدخل عنوان سيرفر وكود جهاز صحيحين."),

        ["Login.Title"] = ("Sign in", "تسجيل الدخول"),
        ["Login.UserName"] = ("User name", "اسم المستخدم"),
        ["Login.Password"] = ("Password", "كلمة المرور"),
        ["Login.Button"] = ("Sign in", "دخول"),
        ["Login.Settings"] = ("Terminal settings", "إعدادات الجهاز"),
        ["Login.Wrong"] = ("Wrong user name or password.", "اسم المستخدم أو كلمة المرور غير صحيحة."),
        ["Login.NeedOnline"] = ("The server is not reachable and this user has never signed in on this terminal. Connect to the server for the first sign-in.", "السيرفر غير متاح وهذا المستخدم لم يسجل دخول على هذا الجهاز من قبل. اتصل بالسيرفر لأول تسجيل دخول."),
        ["Login.Offline"] = ("Signed in offline. Sales will sync when the server is back.", "تم الدخول بدون اتصال. ستتم مزامنة المبيعات عند عودة السيرفر."),

        ["Shell.Sales"] = ("Sales", "المبيعات"),
        ["Shell.Invoices"] = ("Invoices", "الفواتير"),
        ["Shell.Shift"] = ("Shift", "الوردية"),
        ["Shell.Products"] = ("Products", "المنتجات"),
        ["Shell.Inventory"] = ("Inventory", "المخزن"),
        ["Shell.Logout"] = ("Sign out", "خروج"),
        ["Shell.SyncNow"] = ("Sync now", "مزامنة الآن"),
        ["Shell.Online"] = ("Online", "متصل"),
        ["Shell.Offline"] = ("Offline", "غير متصل"),
        ["Shell.Pending"] = ("{0} waiting to sync", "{0} في انتظار المزامنة"),
        ["Shell.LastSync"] = ("Last sync {0:HH:mm}", "آخر مزامنة {0:HH:mm}"),

        ["Sales.Scan"] = ("Scan barcode or type and press Enter", "امسح الباركود أو اكتبه واضغط Enter"),
        ["Sales.Search"] = ("Search products", "بحث عن منتج"),
        ["Sales.All"] = ("All", "الكل"),
        ["Sales.Item"] = ("Item", "الصنف"),
        ["Sales.Qty"] = ("Qty", "الكمية"),
        ["Sales.Price"] = ("Price", "السعر"),
        ["Sales.Total"] = ("Total", "الإجمالي"),
        ["Sales.Subtotal"] = ("Subtotal", "المجموع"),
        ["Sales.Discount"] = ("Discount", "الخصم"),
        ["Sales.Tax"] = ("Tax", "الضريبة"),
        ["Sales.Pay"] = ("Pay", "دفع"),
        ["Sales.PayAndSend"] = ("Pay & send to kitchen", "دفع وإرسال للمطبخ"),
        ["Sales.Clear"] = ("Clear", "مسح"),
        ["Sales.Remove"] = ("Remove", "حذف"),
        ["Sales.Plus"] = ("+1", "+1"),
        ["Sales.Minus"] = ("−1", "−1"),
        ["Sales.SetQty"] = ("Quantity…", "الكمية…"),
        ["Sales.Note"] = ("Note / modifiers…", "ملاحظة / إضافات…"),
        ["Sales.DiscountBtn"] = ("Discount %…", "خصم %…"),
        ["Sales.Coupon"] = ("Coupon…", "كوبون…"),
        ["Sales.Customer"] = ("Customer…", "العميل…"),
        ["Sales.NotFound"] = ("No product found for \"{0}\".", "لا يوجد منتج بالكود \"{0}\"."),
        ["Sales.EnterQty"] = ("Enter the quantity", "أدخل الكمية"),
        ["Sales.EnterWeight"] = ("Enter the weight in kg", "أدخل الوزن بالكيلو"),
        ["Sales.EnterNote"] = ("Note or modifiers (e.g. no sugar)", "ملاحظة أو إضافات (مثل: بدون سكر)"),
        ["Sales.EnterDiscount"] = ("Discount on the whole invoice, in %", "خصم على الفاتورة كلها %"),
        ["Sales.EnterCoupon"] = ("Coupon code", "كود الكوبون"),
        ["Sales.EnterCustomer"] = ("Customer name (and phone)", "اسم العميل (والهاتف)"),
        ["Sales.ManagerPin"] = ("This discount needs a manager PIN", "هذا الخصم يحتاج رمز المدير"),
        ["Sales.WrongPin"] = ("Wrong manager PIN.", "رمز المدير غير صحيح."),
        ["Sales.Empty"] = ("Add at least one item.", "أضف صنفًا واحدًا على الأقل."),
        ["Sales.Done"] = ("Invoice {0} saved.", "تم حفظ الفاتورة {0}."),
        ["Sales.NoShift"] = ("Open a shift first (Shift tab).", "افتح وردية أولاً (من تبويب الوردية)."),
        ["Sales.Retail"] = ("Sale", "بيع"),
        ["Sales.DineIn"] = ("Dine-in", "صالة"),
        ["Sales.Takeaway"] = ("Takeaway", "تيك أواي"),
        ["Sales.Tables"] = ("Tables", "الطاولات"),
        ["Sales.OpenOrders"] = ("Open orders", "الطلبات المفتوحة"),
        ["Sales.SendToKitchen"] = ("Send to kitchen", "إرسال للمطبخ"),
        ["Sales.Ready"] = ("Ready", "جاهز"),
        ["Sales.HandOver"] = ("Handed over", "تم التسليم"),
        ["Sales.Served"] = ("Served", "تم التقديم"),
        ["Sales.CancelOrder"] = ("Cancel order", "إلغاء الطلب"),
        ["Sales.NewOrder"] = ("New order", "طلب جديد"),
        ["Sales.ChooseTable"] = ("Choose a table for the dine-in order.", "اختر طاولة لطلب الصالة."),
        ["Sales.EnterTable"] = ("Table number", "رقم الطاولة"),
        ["Sales.TableBusy"] = ("Table {0} is not free.", "الطاولة {0} غير متاحة."),
        ["Sales.ConfirmCancel"] = ("Cancel this order?", "إلغاء هذا الطلب؟"),
        ["Sales.Sent"] = ("Sent to kitchen: {0}", "تم الإرسال للمطبخ: {0}"),
        ["Sales.TableLabel"] = ("Table {0}", "طاولة {0}"),
        ["Sales.OrderLabel"] = ("Order #{0}", "طلب #{0}"),
        ["Sales.SentMark"] = ("✓ sent", "✓ أُرسل"),

        ["Pay.Title"] = ("Payment", "الدفع"),
        ["Pay.Due"] = ("Amount due", "المطلوب"),
        ["Pay.Cash"] = ("Cash", "نقدي"),
        ["Pay.Card"] = ("Card", "بطاقة"),
        ["Pay.Wallet"] = ("Wallet", "محفظة"),
        ["Pay.StoreCredit"] = ("Store credit", "رصيد المتجر"),
        ["Pay.Exact"] = ("Exact", "المبلغ بالضبط"),
        ["Pay.Change"] = ("Change", "الباقي"),
        ["Pay.Remaining"] = ("Remaining", "المتبقي"),
        ["Pay.Confirm"] = ("Confirm payment", "تأكيد الدفع"),
        ["Pay.NonCashTooMuch"] = ("Card and wallet cannot be more than the total.", "البطاقة والمحفظة لا يمكن أن تزيد عن الإجمالي."),

        ["Invoices.Title"] = ("Invoices on this terminal", "فواتير هذا الجهاز"),
        ["Invoices.Number"] = ("Number", "الرقم"),
        ["Invoices.Time"] = ("Time", "الوقت"),
        ["Invoices.Type"] = ("Type", "النوع"),
        ["Invoices.Cashier"] = ("Cashier", "الكاشير"),
        ["Invoices.Sync"] = ("Sync", "المزامنة"),
        ["Invoices.Reprint"] = ("Reprint", "إعادة طباعة"),
        ["Invoices.Refresh"] = ("Refresh", "تحديث"),
        ["Invoices.Synced"] = ("Synced", "تمت"),
        ["Invoices.Waiting"] = ("Waiting", "في الانتظار"),
        ["Invoices.Failed"] = ("Refused: {0}", "مرفوضة: {0}"),

        ["Shift.Title"] = ("Cash drawer shift", "وردية الدرج"),
        ["Shift.None"] = ("No open shift on this terminal.", "لا توجد وردية مفتوحة على هذا الجهاز."),
        ["Shift.OpeningCash"] = ("Opening cash", "نقدية البداية"),
        ["Shift.Open"] = ("Open shift", "فتح وردية"),
        ["Shift.CountedCash"] = ("Counted cash", "النقدية المعدودة"),
        ["Shift.Close"] = ("Close shift (Z report)", "إغلاق الوردية (تقرير Z)"),
        ["Shift.PrintX"] = ("Print X report", "طباعة تقرير X"),
        ["Shift.OpenedAt"] = ("Opened at", "وقت الفتح"),
        ["Shift.Invoices"] = ("Invoices", "عدد الفواتير"),
        ["Shift.Net"] = ("Net sales", "صافي المبيعات"),
        ["Shift.Returns"] = ("Returns", "المرتجعات"),
        ["Shift.Expected"] = ("Expected cash", "النقدية المتوقعة"),
        ["Shift.Difference"] = ("Difference", "الفرق"),
        ["Shift.ConfirmClose"] = ("Close the shift with {0:N2} counted?", "إغلاق الوردية بنقدية معدودة {0:N2}؟"),
        ["Shift.AlreadyOpen"] = ("A shift is already open on this terminal.", "توجد وردية مفتوحة بالفعل على هذا الجهاز."),

        ["Receipt.Invoice"] = ("Invoice", "فاتورة"),
        ["Receipt.SimplifiedTaxInvoice"] = ("Simplified Tax Invoice", "فاتورة ضريبية مبسطة"),
        ["Receipt.CreditNote"] = ("Credit Note", "إشعار دائن"),
        ["Receipt.VatNumber"] = ("VAT No.", "الرقم الضريبي"),
        ["Receipt.Date"] = ("Date", "التاريخ"),
        ["Receipt.Cashier"] = ("Cashier", "الكاشير"),
        ["Receipt.Paid"] = ("Paid", "المدفوع"),
        ["Receipt.Change"] = ("Change", "الباقي"),
        ["Receipt.ThankYou"] = ("Thank you for your visit!", "شكرًا لزيارتكم!"),
        ["Receipt.Kitchen"] = ("KITCHEN", "المطبخ"),
        ["Receipt.XReport"] = ("X report", "تقرير X"),
        ["Receipt.ZReport"] = ("Z report — shift closed", "تقرير Z - إغلاق الوردية"),

        ["Error.InvalidQuantity"] = ("The quantity must be greater than zero.", "يجب أن تكون الكمية أكبر من صفر."),
        ["Error.InvalidAmount"] = ("The amount is not valid.", "المبلغ غير صحيح."),
        ["Error.InvalidDiscount"] = ("The discount must be between 0 and 100%.", "يجب أن يكون الخصم بين 0 و 100%."),
        ["Error.PaymentInsufficient"] = ("The payment is less than the total.", "المدفوع أقل من الإجمالي."),
        ["Error.NonCashOverpayment"] = ("Card and wallet cannot be more than the total.", "البطاقة والمحفظة لا يمكن أن تزيد عن الإجمالي."),
        ["Error.TakeawayMustBePaidFirst"] = ("Takeaway orders are paid before they go to the kitchen.", "طلبات التيك أواي تُدفع قبل إرسالها للمطبخ."),
        ["Error.UnsentItems"] = ("Send all items to the kitchen before closing the bill.", "أرسل كل الأصناف للمطبخ قبل إغلاق الحساب."),
        ["Error.OrderAlreadyPaid"] = ("This order is already paid.", "تم دفع هذا الطلب بالفعل."),
        ["Error.OrderClosed"] = ("This order is closed.", "هذا الطلب مغلق."),
        ["Error.NothingToSend"] = ("There are no new items to send.", "لا توجد أصناف جديدة للإرسال."),
        ["Error.InvalidOrderState"] = ("Not allowed at this stage of the order.", "غير مسموح في هذه المرحلة من الطلب."),
        ["Error.TableRequired"] = ("Choose a table for a dine-in order.", "اختر طاولة لطلب الصالة."),
        ["Error.EmptyCart"] = ("Add at least one item.", "أضف صنفًا واحدًا على الأقل."),
        ["Error.ShiftNotOpen"] = ("Open a shift first (Shift tab).", "افتح وردية أولاً (من تبويب الوردية)."),
        ["Error.ProductInactive"] = ("\"{0}\" is not available for sale.", "\"{0}\" غير متاح للبيع."),
        ["Error.DuplicateName"] = ("Invoice number already used on the server — check the terminal code.", "رقم الفاتورة مستخدم على السيرفر - راجع كود الجهاز."),
        ["Error.ProductNotFound"] = ("Product not found.", "المنتج غير موجود."),

        ["Shell.Zatca"] = ("ZATCA", "ZATCA"),
        ["Zatca.Title"] = ("ZATCA e-invoicing (Fatoora)", "الفوترة الإلكترونية - فاتورة (ZATCA)"),
        ["Zatca.Status"] = ("This till", "حالة هذا الجهاز"),
        ["Zatca.NotRegistered"] = ("Not registered. Invoices are issued with the basic QR code and are not signed.", "غير مسجّل. الفواتير تصدر بالـ QR الأساسي وبدون توقيع."),
        ["Zatca.Registered"] = ("Registered as {0} on {1}. Certificate valid until {2}. Invoices are signed.", "مسجّل باسم {0} على {1}. الشهادة سارية حتى {2}. الفواتير تصدر موقّعة."),
        ["Zatca.Intro"] = ("Each till is registered once. Generate an OTP in the Fatoora portal (Onboard new solution unit), enter it below and press Register. The till creates its own key, passes ZATCA's compliance checks and installs its certificate.",
                           "كل جهاز كاشير بيتسجّل مرة واحدة. طلّع رمز OTP من بوابة فاتورة (تسجيل وحدة حل جديدة)، اكتبه هنا واضغط تسجيل. الجهاز هيعمل مفتاحه الخاص، ويعدّي فحوصات المطابقة، ويركّب شهادته."),
        ["Zatca.Environment"] = ("Platform", "المنصة"),
        ["Zatca.Env.Sandbox"] = ("Developer sandbox (testing)", "بيئة المطورين (تجربة)"),
        ["Zatca.Env.Simulation"] = ("Simulation", "بيئة المحاكاة"),
        ["Zatca.Env.Production"] = ("Production (real invoices)", "الإنتاج (فواتير حقيقية)"),
        ["Zatca.SandboxHint"] = ("Sandbox certificates are for testing only: invoices signed with them are not valid tax invoices.", "شهادات بيئة التجربة للاختبار فقط: الفواتير الموقّعة بيها مش فواتير ضريبية معتمدة."),
        ["Zatca.Otp"] = ("OTP", "رمز التحقق (OTP)"),
        ["Zatca.OtpHint"] = ("The OTP is valid for one hour.", "رمز OTP صالح لمدة ساعة."),
        ["Zatca.Branch"] = ("Branch name", "اسم الفرع"),
        ["Zatca.Register"] = ("Register this till", "تسجيل هذا الجهاز"),
        ["Zatca.Step.compliance-csid"] = ("Requesting the compliance certificate…", "جاري طلب شهادة المطابقة…"),
        ["Zatca.Step.compliance-invoice"] = ("Compliance check: invoice…", "فحص المطابقة: فاتورة…"),
        ["Zatca.Step.compliance-credit note"] = ("Compliance check: credit note…", "فحص المطابقة: إشعار دائن…"),
        ["Zatca.Step.compliance-debit note"] = ("Compliance check: debit note…", "فحص المطابقة: إشعار مدين…"),
        ["Zatca.Step.production-csid"] = ("Requesting the production certificate…", "جاري طلب شهادة الإنتاج…"),
        ["Zatca.Done"] = ("The till is registered with ZATCA. Invoices are signed from the next sale.", "تم تسجيل الجهاز في ZATCA. الفواتير هتصدر موقّعة من البيعة الجاية."),
        ["Zatca.ConfirmReplace"] = ("This till is already registered. Register again with a new key and certificate?", "الجهاز ده مسجّل بالفعل. تسجيل من جديد بمفتاح وشهادة جديدة؟"),
        ["Zatca.ConfirmProduction"] = ("Register on the PRODUCTION platform? Invoices from this till will be real tax invoices reported to ZATCA.", "تسجيل على منصة الإنتاج؟ فواتير الجهاز ده هتبقى فواتير ضريبية حقيقية بتتبلّغ لـ ZATCA."),
        ["Zatca.SellerIncomplete"] = ("The store's tax details are incomplete:", "بيانات المنشأة الضريبية ناقصة:"),
        ["Zatca.OtpRequired"] = ("Enter the OTP from the Fatoora portal.", "اكتب رمز OTP من بوابة فاتورة."),
        ["Zatca.ComplianceFailed"] = ("ZATCA rejected the compliance {0}:", "ZATCA رفضت فحص المطابقة ({0}):"),
        ["Zatca.Rejected"] = ("ZATCA rejected the request (check the OTP and the tax details):\n{0}", "ZATCA رفضت الطلب (راجع رمز OTP والبيانات الضريبية):\n{0}"),
        ["Zatca.ApiFailed"] = ("ZATCA returned an error:\n{0}", "ZATCA رجّعت خطأ:\n{0}"),
        ["Zatca.NoConnection"] = ("Could not reach ZATCA. Check the internet connection.\n{0}", "تعذّر الاتصال بـ ZATCA. اتأكد من الإنترنت.\n{0}"),
        ["Zatca.Busy"] = ("ZATCA is limiting requests right now. Wait a few minutes and try again.", "ZATCA مقيّدة عدد الطلبات حاليًا. استنى كام دقيقة وجرّب تاني."),
        ["Zatca.NotEnabled"] = ("Saudi e-invoicing is not switched on in the store settings.", "الفوترة الإلكترونية السعودية مش مفعّلة في إعدادات المنشأة."),
        ["Zatca.NoPermission"] = ("Your account is not allowed to change settings.", "حسابك غير مسموح له بتغيير الإعدادات."),

        ["Inventory.Title"] = ("Inventory", "المخزن"),
        ["Inventory.Refresh"] = ("Refresh", "تحديث"),
        ["Inventory.LowOnly"] = ("Low stock only", "المنخفض فقط"),
        ["Inventory.Product"] = ("Product", "المنتج"),
        ["Inventory.Warehouse"] = ("Warehouse", "المستودع"),
        ["Inventory.OnHand"] = ("On hand", "المتاح"),
        ["Inventory.Reorder"] = ("Reorder", "حد التنبيه"),
        ["Inventory.Qty"] = ("Quantity", "الكمية"),
        ["Inventory.UnitCost"] = ("Unit cost", "سعر التكلفة"),
        ["Inventory.Batch"] = ("Batch (optional)", "التشغيلة (اختياري)"),
        ["Inventory.Reference"] = ("Reference (optional)", "مرجع (اختياري)"),
        ["Inventory.ReceiveTitle"] = ("Receive goods", "استلام بضاعة"),
        ["Inventory.ReceiveHint"] = ("Adds to stock and updates the weighted-average cost.", "تضيف للمخزون وتحدّث متوسط التكلفة المرجّح."),
        ["Inventory.Receive"] = ("Receive", "استلام"),
        ["Inventory.AdjustTitle"] = ("Stock adjustment", "تعديل مخزون"),
        ["Inventory.AdjustHint"] = ("Positive = found extra, negative = loss / damage.", "موجب = إضافة، سالب = نقص / تلف."),
        ["Inventory.AdjustQty"] = ("Change (+/−)", "التغيير (+/-)"),
        ["Inventory.Reason"] = ("Reason", "السبب"),
        ["Inventory.Adjust"] = ("Adjust", "تعديل"),
        ["Inventory.Count"] = ("{0} items", "{0} صنف"),
        ["Inventory.Received"] = ("Received {0} of {1}.", "تم استلام {0} من {1}."),
        ["Inventory.Adjusted"] = ("Adjusted {0} of {1}.", "تم تعديل {0} من {1}."),
        ["Inventory.PickProduct"] = ("Pick a product.", "اختر منتجًا."),
        ["Inventory.InvalidQty"] = ("Enter a valid quantity.", "اكتب كمية صحيحة."),
        ["Inventory.InvalidCost"] = ("Enter a valid cost.", "اكتب تكلفة صحيحة."),
        ["Inventory.ReasonRequired"] = ("Enter a reason for the adjustment.", "اكتب سبب التعديل."),
        ["Inventory.NeedOnline"] = ("Server is unreachable. Inventory is managed on the server; the till must be online.", "السيرفر غير متاح. المخزن بيتدار على السيرفر، لازم الكاشير يكون متصل."),
        ["Inventory.NoPermission"] = ("Your account is not allowed to manage inventory.", "حسابك غير مسموح له بإدارة المخزن."),

        ["Shell.Audit"] = ("Audit log", "سجل الأنشطة"),
        ["Audit.Title"] = ("Audit log", "سجل الأنشطة"),
        ["Audit.From"] = ("From", "من"),
        ["Audit.To"] = ("To", "إلى"),
        ["Audit.Action"] = ("Action", "الحدث"),
        ["Audit.Search"] = ("Search", "بحث"),
        ["Audit.Time"] = ("Time", "الوقت"),
        ["Audit.User"] = ("User", "المستخدم"),
        ["Audit.Terminal"] = ("Terminal", "الكاشير"),
        ["Audit.Entity"] = ("Entity", "الكيان"),
        ["Audit.Details"] = ("Details", "التفاصيل"),
        ["Audit.Ip"] = ("IP", "IP"),
        ["Audit.Export"] = ("Export CSV", "تصدير CSV"),
        ["Audit.Count"] = ("{0} entries", "{0} سجل"),
        ["Audit.PageInfo"] = ("Page {0} / {1} ({2} total)", "صفحة {0} / {1} ({2} إجمالي)"),
        ["Audit.Exported"] = ("Exported to {0}", "تم التصدير إلى {0}"),
        ["Audit.NeedOnline"] = ("Server is unreachable. Audit log is on the server; the till must be online.", "السيرفر غير متاح. سجل الأنشطة على السيرفر، لازم الكاشير يكون متصل."),
        ["Audit.NoPermission"] = ("Your account is not allowed to view the audit log.", "حسابك غير مسموح له بمشاهدة سجل الأنشطة."),
        ["Audit.Verify"] = ("Verify integrity", "تحقق من السلامة"),
        ["Audit.ChainValid"] = ("Chain OK — {0} rows verified ✓", "السلسلة سليمة — تم التحقق من {0} سجل ✓"),
        ["Audit.ChainBroken"] = ("TAMPER DETECTED at row {0}! ({1} rows checked)", "تم اكتشاف تلاعب في السجل {0}! (تم فحص {1} سجل)"),

        ["Products.Title"] = ("Products", "المنتجات"),
        ["Products.New"] = ("New product", "منتج جديد"),
        ["Products.Edit"] = ("Edit product", "تعديل المنتج"),
        ["Products.SearchBtn"] = ("Search", "بحث"),
        ["Products.Name"] = ("Name", "الاسم"),
        ["Products.NameAr"] = ("Name in Arabic", "الاسم بالعربي"),
        ["Products.NameEn"] = ("Name in English (optional)", "الاسم بالإنجليزي (اختياري)"),
        ["Products.Sku"] = ("Code (SKU)", "كود الصنف"),
        ["Products.SkuHint"] = ("Leave the code empty to use the barcode or an automatic code.", "اترك الكود فارغًا لاستخدام الباركود أو كود تلقائي."),
        ["Products.Category"] = ("Category", "القسم"),
        ["Products.NoCategory"] = ("— No category —", "— بدون قسم —"),
        ["Products.AddCategory"] = ("New category", "قسم جديد"),
        ["Products.CategoryName"] = ("Category name", "اسم القسم"),
        ["Products.SalePrice"] = ("Sale price", "سعر البيع"),
        ["Products.Cost"] = ("Cost", "التكلفة"),
        ["Products.Unit"] = ("Unit", "الوحدة"),
        ["Products.Barcode"] = ("Barcode", "الباركود"),
        ["Products.Generate"] = ("Generate", "توليد"),
        ["Products.BarcodeHint"] = ("Scan or type a barcode. \"Generate\" creates an in-store barcode for a saved product.", "امسح أو اكتب الباركود. زر \"توليد\" ينشئ باركود داخلي لمنتج محفوظ."),
        ["Products.Reorder"] = ("Reorder level (low-stock alert)", "حد إعادة الطلب (تنبيه نقص المخزون)"),
        ["Products.TrackStock"] = ("Track stock", "متابعة المخزون"),
        ["Products.Weighed"] = ("Sold by weight (scale)", "يباع بالوزن (ميزان)"),
        ["Products.IsActive"] = ("Available for sale", "متاح للبيع"),
        ["Products.Status"] = ("Status", "الحالة"),
        ["Products.Active"] = ("Active", "متاح"),
        ["Products.Inactive"] = ("Stopped", "موقوف"),
        ["Products.Count"] = ("{0} products", "{0} منتج"),
        ["Products.Saved"] = ("Saved \"{0}\". The till catalog is updating.", "تم حفظ \"{0}\". جاري تحديث كتالوج الكاشير."),
        ["Products.BarcodeAdded"] = ("Barcode {0} added.", "تمت إضافة الباركود {0}."),
        ["Products.NameRequired"] = ("Enter the product name.", "أدخل اسم المنتج."),
        ["Products.InvalidPrice"] = ("Enter a valid sale price.", "أدخل سعر بيع صحيح."),
        ["Products.InvalidCost"] = ("The cost is not valid.", "التكلفة غير صحيحة."),
        ["Products.NeedOnline"] = ("Adding products needs a connection to the server. Sign out and sign in again while online.", "إضافة المنتجات تحتاج اتصال بالسيرفر. سجّل خروج ثم دخول وأنت متصل."),
        ["Products.NoPermission"] = ("Your account is not allowed to manage products.", "حسابك غير مسموح له بإدارة المنتجات."),
    };
}
