using System.Reflection;
using System.Text.Json;

namespace InvoiceDesk;

public record Vendor(string VendorId, string Name, string RemitToAccountLast4, string PhoneOnFile);
public record PoLine(int Line, string Description, decimal Quantity, string Unit, decimal UnitPrice);
public record PurchaseOrder(string PoNumber, string VendorId, string Issued, IReadOnlyList<PoLine> Lines);
public record ReceiptLine(int PoLine, decimal Quantity);
public record Receipt(string Id, string PoNumber, string Date, IReadOnlyList<ReceiptLine> Lines);
public record PaidInvoice(string InvoiceNumber, string VendorId, string PoNumber, decimal Total, string Paid);

/// <summary>
/// The application's own copy of the purchasing records: the same files the agent reads, embedded from the agent
/// project. The application recomputes every check from them and never takes the agent's word for a number.
/// </summary>
public sealed class PurchasingRecords(IReadOnlyList<Vendor> vendors, IReadOnlyList<PurchaseOrder> orders, IReadOnlyList<Receipt> receipts, IReadOnlyList<PaidInvoice> paid)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static PurchasingRecords Bundled { get; } = new(
        Read<List<Vendor>>("purchasing/vendors.json"), Read<List<PurchaseOrder>>("purchasing/purchase-orders.json"),
        Read<List<ReceiptFile>>("purchasing/receipts.json").Select(r => new Receipt(r.Receipt, r.PoNumber, r.Date, r.Lines)).ToList(),
        Read<List<PaidInvoice>>("purchasing/paid-invoices.json"));

    record ReceiptFile(string Receipt, string PoNumber, string Date, IReadOnlyList<ReceiptLine> Lines);

    static T Read<T>(string name) => JsonSerializer.Deserialize<T>(Resources.Text(name), Json) ?? throw new InvalidDataException($"{name} is empty.");

    public Vendor? Vendor(string id) => vendors.FirstOrDefault(v => v.VendorId == id);
    public PurchaseOrder? Order(string poNumber) => orders.FirstOrDefault(o => o.PoNumber == poNumber);
    public decimal Received(string poNumber, int line) => receipts.Where(r => r.PoNumber == poNumber).SelectMany(r => r.Lines).Where(l => l.PoLine == line).Sum(l => l.Quantity);
    public IEnumerable<PaidInvoice> Paid(string vendorId) => paid.Where(p => p.VendorId == vendorId);
}

/// <summary>An invoice in today's batch: the header captured at intake and the document's text.</summary>
public record Invoice(string InvoiceNumber, string VendorId, string PoNumber, decimal Total, string File)
{
    public string Text { get; init; } = "";
}

public record Batch(string Title, string Note, IReadOnlyList<Invoice> Invoices);

public static class Intake
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Batch Bundled { get; } = Load();

    static Batch Load()
    {
        var file = JsonSerializer.Deserialize<IntakeFile>(Resources.Text("intake.json"), Json) ?? throw new InvalidDataException("intake.json is empty.");
        return new Batch(file.Batch, file.Note, file.Invoices.Select(i => i with { Text = Resources.Text($"invoices/{i.File}").Replace("\r\n", "\n") }).ToList());
    }

    record IntakeFile(string Batch, string Note, IReadOnlyList<Invoice> Invoices);
}

/// <summary>Reads the files embedded in the application.</summary>
static class Resources
{
    public static string Text(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded file {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static bool Exists(string name) => Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains(name);
}
