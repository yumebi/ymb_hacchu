using System.Text.Json;
using System.Text.Json.Serialization;

namespace YmbHacchu.Core;

// 発注データ(data.json)の形。Electron 版・Tauri 版と同じ形で読み書きする。
// 知らない項目は、そのまま残して書き戻す(JsonExtensionData)。

public sealed class Sender
{
    public string Name { get; set; } = "";
    public string Zip { get; set; } = "";
    public string Addr { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Client
{
    public string Name { get; set; } = "";
    public string Zip { get; set; } = "";
    public string Addr { get; set; } = "";
    public string Suffix { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Item
{
    public string Name { get; set; } = "";
    public string Qty { get; set; } = "";
    public string Unit { get; set; } = "";
    public string Price { get; set; } = "";
    public string Amount { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public Item Clone() => new() { Name = Name, Qty = Qty, Unit = Unit, Price = Price, Amount = Amount };
}

public sealed class Template
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ClientZip { get; set; } = "";
    public string ClientAddr { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string ClientSuffix { get; set; } = "";
    public string Remarks { get; set; } = "";
    public List<Item> Items { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Order
{
    public string Id { get; set; } = "";
    public string No { get; set; } = "";
    public string Date { get; set; } = "";
    public string SenderName { get; set; } = "";
    public string SenderZip { get; set; } = "";
    public string SenderAddr { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string ClientZip { get; set; } = "";
    public string ClientAddr { get; set; } = "";
    public string ClientSuffix { get; set; } = "";
    public string Remarks { get; set; } = "";
    public List<Item> Items { get; set; } = new();
    public double Subtotal { get; set; }
    public double Tax { get; set; }
    public double Total { get; set; }
    public string? CreatedAt { get; set; }
    public string? UpdatedAt { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class AppData
{
    public List<Sender> Senders { get; set; } = new();
    public List<Client> Clients { get; set; } = new();
    public List<Template> Templates { get; set; } = new();
    public List<Order> Orders { get; set; } = new();
    public int LastNo { get; set; } = 1;
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}
