using YmbHacchu.Core;

namespace YmbHacchu;

/// <summary>明細の1行。数量か単価を変えると、両方が数値のとき、金額を自動で計算する。</summary>
public sealed class ItemVM : Bindable
{
    private string _name = "", _qty = "", _unit = "", _price = "", _amount = "";

    public event Action? Changed;

    public ItemVM() { }

    public ItemVM(Item it)
    {
        _name = it.Name; _qty = it.Qty; _unit = it.Unit; _price = it.Price; _amount = it.Amount;
    }

    public string Name { get => _name; set { if (Set(ref _name, value)) Changed?.Invoke(); } }
    public string Unit { get => _unit; set { if (Set(ref _unit, value)) Changed?.Invoke(); } }

    public string Qty
    {
        get => _qty;
        set { if (Set(ref _qty, value)) { AutoAmount(); Changed?.Invoke(); } }
    }

    public string Price
    {
        get => _price;
        set { if (Set(ref _price, value)) { AutoAmount(); Changed?.Invoke(); } }
    }

    public string Amount { get => _amount; set { if (Set(ref _amount, value)) Changed?.Invoke(); } }

    private void AutoAmount()
    {
        if (Calc.AutoAmount(_qty, _price) is { } a) { _amount = a; Raise(nameof(Amount)); }
    }

    public Item ToItem() => new() { Name = Name, Qty = Qty, Unit = Unit, Price = Price, Amount = Amount };
}
