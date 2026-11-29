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
    };
}
