using System.Reflection;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;

namespace InvoiceAgent;

public record Vendor(string VendorId, string Name, string RemitToAccountLast4, string PhoneOnFile);
public record PoLine(int Line, string Description, decimal Quantity, string Unit, decimal UnitPrice);
public record PurchaseOrder(string PoNumber, string VendorId, string Issued, IReadOnlyList<PoLine> Lines);
public record ReceiptLine(int PoLine, decimal Quantity);
public record Receipt(string ReceiptId, string PoNumber, string Date, IReadOnlyList<ReceiptLine> Lines);
public record PaidInvoice(string InvoiceNumber, string VendorId, string PoNumber, decimal Total, string Paid);

/// <summary>One read-only lookup the agent's code made, shown to the reviewer so they can see what the agent consulted.</summary>
public record Lookup(string Name, string Argument, bool Found, string Source);

/// <summary>
/// The purchasing records the agent may read: purchase orders, goods receipts, vendors, paid invoices and the accounts
/// payable policy. Nothing here can write; the agent has no tool that pays, changes a vendor or stores anything.
/// </summary>
public sealed class PurchasingRecords(IReadOnlyList<Vendor> vendors, IReadOnlyList<PurchaseOrder> orders, IReadOnlyList<Receipt> receipts,
    IReadOnlyList<PaidInvoice> paid, string policy, string source)
{
    public const string PolicyFile = "ap-policy.md";
    public static readonly string[] Files = ["vendors.json", "purchase-orders.json", "receipts.json", "paid-invoices.json", PolicyFile];
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Source => source;
    public string Policy => policy;

    public static PurchasingRecords Parse(Func<string, string> read, string source) => new(
        Deserialize<List<Vendor>>(read("vendors.json")),
        Deserialize<List<PurchaseOrder>>(read("purchase-orders.json")),
        // The receipt file names its ID "receipt".
        Deserialize<List<ReceiptFile>>(read("receipts.json")).Select(r => new Receipt(r.Receipt, r.PoNumber, r.Date, r.Lines)).ToList(),
        Deserialize<List<PaidInvoice>>(read("paid-invoices.json")),
        read(PolicyFile), source);

    static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json, Json) ?? throw new InvalidDataException("A purchasing record file is empty.");

    record ReceiptFile(string Receipt, string PoNumber, string Date, IReadOnlyList<ReceiptLine> Lines);

    // The lookups. Each records what it was asked and whether it found anything.
    public Vendor? GetVendor(string vendorId, List<Lookup> trace) => Trace(trace, "get_vendor", vendorId, vendors.FirstOrDefault(v => v.VendorId == vendorId));
    public PurchaseOrder? GetPurchaseOrder(string poNumber, List<Lookup> trace) => Trace(trace, "get_purchase_order", poNumber, orders.FirstOrDefault(o => o.PoNumber == poNumber));
    public IReadOnlyList<Receipt> GetReceipts(string poNumber, List<Lookup> trace) => Trace(trace, "get_receipts", poNumber, receipts.Where(r => r.PoNumber == poNumber).ToList());
    public IReadOnlyList<PaidInvoice> FindPaidInvoices(string vendorId, List<Lookup> trace) => Trace(trace, "find_paid_invoices", vendorId, paid.Where(p => p.VendorId == vendorId).ToList());
    public string GetPolicy(List<Lookup> trace) => Trace(trace, "get_ap_policy", "", policy);

    T Trace<T>(List<Lookup> trace, string name, string argument, T result)
    {
        trace.Add(new Lookup(name, argument, result is not null && (result is not System.Collections.ICollection c || c.Count > 0), source));
        return result;
    }
}

public interface IRecordsSource
{
    string Label { get; }
    Task<PurchasingRecords> LoadAsync(CancellationToken ct);
}

/// <summary>The records bundled with the agent's code: the offline default, and what CI tests.</summary>
public sealed class BundledRecords : IRecordsSource
{
    public string Label => "bundled";
    public static PurchasingRecords Records { get; } = PurchasingRecords.Parse(name => Resources.Text($"purchasing/{name}"), "bundled");
    public Task<PurchasingRecords> LoadAsync(CancellationToken ct) => Task.FromResult(Records);
}

/// <summary>The records could not be read. The review stops with this message; nothing is substituted.</summary>
public sealed class RecordsUnavailableException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// The same records in an Azure Storage container, read with the agent's own Microsoft Entra identity. No key or
/// connection string exists; the agent identity needs Storage Blob Data Reader on the container.
/// </summary>
public sealed class BlobRecords(Uri container, TokenCredential credential, BlobClientOptions? options = null) : IRecordsSource
{
    readonly BlobContainerClient client = new(container, credential, options);
    readonly SemaphoreSlim gate = new(1, 1);
    PurchasingRecords? loaded;

    // Not the account's host name: the label reaches the app's page and the recordings, which name no Azure resource.
    public string Label => "blob storage";

    public async Task<PurchasingRecords> LoadAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (loaded is not null) return loaded;
            var texts = new Dictionary<string, string>();
            try
            {
                foreach (var name in PurchasingRecords.Files)
                    texts[name] = (await client.GetBlobClient(name).DownloadContentAsync(ct)).Value.Content.ToString();
            }
            // A role assigned to the agent's identity can take minutes to apply: on 2026-10-28 the first read, one minute
            // after the assignment, returned 403 AuthorizationPermissionMismatch.
            catch (RequestFailedException ex)
            {
                throw new RecordsUnavailableException($"The agent could not read its purchasing records from blob storage (HTTP {ex.Status}, {ex.ErrorCode}). " +
                    "If its Storage Blob Data Reader role was just assigned, wait a few minutes and try again.", ex);
            }
            catch (AuthenticationFailedException ex)
            {
                throw new RecordsUnavailableException("The agent could not get a token for blob storage with its identity.", ex);
            }
            // The records are read once per session sandbox; a new session reads them again.
            return loaded = PurchasingRecords.Parse(n => texts[n], "blob storage");
        }
        finally { gate.Release(); }
    }
}

/// <summary>Reads the files embedded in the agent.</summary>
public static class Resources
{
    public static string Text(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded file {name} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
