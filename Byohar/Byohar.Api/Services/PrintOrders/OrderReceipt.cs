using System.Net;
using System.Text;
using Byohar.Application.Features.Invitations;
using Byohar.Application.Features.Notifications;
using Byohar.Application.Features.ShagunBook;
using Byohar.Domain.Entities.Invitations;
using Byohar.Domain.Entities.PrintOrders;

namespace Byohar.Api.Services.PrintOrders;

/// <summary>The page that becomes the payment receipt of a paid order: one A4 sheet, in English or Hindi.</summary>
public static class OrderReceipt
{
    public static string Html(PrintOrder o, string? paymentId, bool hindi)
    {
        string T(string en, string hi) => hindi ? hi : en;
        static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        static string Money(decimal amount) => ShagunBookBuilder.Rupees(amount);
        var language = hindi ? CardLanguage.Hindi : CardLanguage.English;
        var rows = new StringBuilder();
        void Row(string label, string value, string css = "") => rows.Append($"<tr class=\"{css}\"><td>{E(label)}</td><td>{E(value)}</td></tr>");

        var copies = o.Items.Sum(i => i.Quantity);
        if (o.Kind == PrintOrderKind.Book)
        {
            Row($"{T(o.EditionName ?? "", o.EditionNameHi ?? "")} × {copies}", Money(o.BookPriceInr * copies));
            var extra = Math.Max(0, o.Pages - o.IncludedPages);
            if (extra > 0) Row(T($"Extra pages: {extra}", $"अतिरिक्त पन्ने: {extra}") + $" × {copies}", Money(extra * o.ExtraPageInr * copies));
        }
        else
            foreach (var i in o.Items)
                Row($"{T("Printed cards", "छपे हुए कार्ड")}, {(i.Language == CardLanguage.Hindi ? "हिन्दी" : "English")}: {i.Quantity} × {Money(i.PricePerCardInr)}", Money(i.AmountInr));
        Row(T("Delivery", "डिलीवरी"), o.DeliveryInr == 0 ? T("Free", "मुफ़्त") : Money(o.DeliveryInr));
        if (!o.PricesIncludeGst) Row($"GST ({o.GstPercent:0.##}%)", Money(o.GstInr));
        Row(T("Total paid", "कुल भुगतान"), Money(o.TotalInr), "total");
        if (o.PricesIncludeGst) Row(T($"GST in the total ({o.GstPercent:0.##}%)", $"कुल में शामिल GST ({o.GstPercent:0.##}%)"), Money(o.GstInr));

        var state = o.State switch
        {
            BookState.Refunded => T("This order was refunded.", "इस ऑर्डर का पैसा लौटा दिया गया है।"),
            BookState.Cancelled => T("This order is cancelled.", "यह ऑर्डर रद्द हो गया है।"),
            _ => "",
        };
        return $$"""
            <!DOCTYPE html>
            <html lang="{{(hindi ? "hi" : "en")}}"><head><meta charset="utf-8">
            <style>@import url('https://fonts.googleapis.com/css2?family=Tiro+Devanagari+Hindi&display=swap');
            @page { size: 210mm 297mm; margin: 0 } * { box-sizing: border-box; -webkit-print-color-adjust: exact }
            html, body { margin: 0 } body { font: 11.5pt/1.55 'Tiro Devanagari Hindi', 'Nirmala UI', Georgia, serif; color: #2b1a1d }
            .sheet { width: 210mm; height: 297mm; padding: 20mm; overflow: hidden }
            h1 { margin: 0; font-size: 24pt; color: #6e1423 } h2 { margin: 9mm 0 2mm; font-size: 12pt; color: #6e1423 }
            .top { display: flex; justify-content: space-between; align-items: flex-end; border-bottom: .6mm solid #c99a2e; padding-bottom: 5mm }
            table { width: 100%; border-collapse: collapse } td { padding: 2.2mm 0; border-bottom: .2mm solid #eadfcc; vertical-align: top; overflow-wrap: anywhere }
            td:last-child { text-align: right; padding-left: 8mm } .total td { font-size: 14pt; font-weight: 700; color: #6e1423 }
            p { margin: 0; overflow-wrap: anywhere } .state { margin-top: 6mm; font-weight: 700; color: #b3261e } .small { margin-top: 10mm; font-size: 9.5pt; color: #76666a }</style></head>
            <body data-ready="1"><main class="sheet">
            <div class="top"><h1>Shagun</h1><p>{{T("Payment receipt", "भुगतान की रसीद")}}</p></div>
            {{(state.Length > 0 ? $"<p class=\"state\">{E(state)}</p>" : "")}}
            <h2>{{T("Order", "ऑर्डर")}} {{o.Number}}</h2>
            <table><tr><td>{{T("Paid on", "भुगतान की तारीख")}}</td><td>{{E(CardDates.Full(WeddingClock.DateOf(o.PaidOn!.Value).ToDateTime(TimeOnly.MinValue), language))}}</td></tr>
            <tr><td>{{T("Payment number", "भुगतान नंबर")}}</td><td>{{E(paymentId ?? "-")}}</td></tr></table>
            <h2>{{T("What you bought", "आपने क्या ख़रीदा")}}</h2><table>{{rows}}</table>
            <h2>{{T("Delivery to", "डिलीवरी का पता")}}</h2>
            <p>{{E(o.DeliveryName)}}<br>{{E(o.DeliveryAddress)}}<br>PIN {{E(o.DeliveryPin)}}<br>{{E(o.DeliveryMobile)}}</p>
            <p class="small">{{T("This is a payment receipt, not a tax invoice.", "यह भुगतान की रसीद है, टैक्स इनवॉइस नहीं।")}}</p>
            </main></body></html>
            """;
    }
}
