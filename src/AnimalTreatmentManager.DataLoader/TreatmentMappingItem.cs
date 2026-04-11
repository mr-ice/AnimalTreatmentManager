using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AnimalTreatmentManager.DataLoader;

/// <summary>One row in the treatment-to-conditions editor grid.</summary>
internal sealed class TreatmentMappingItem : INotifyPropertyChanged
{
    private string _treatmentName = "";
    private bool _fleaTick;
    private bool _heartworm;
    private bool _rabies;
    private bool _bordatella;
    private bool _dapp;
    private bool _fvrcp;
    private bool _altered;

    public string TreatmentName
    {
        get => _treatmentName;
        set { _treatmentName = value ?? ""; OnPropertyChanged(); }
    }

    public bool FleaTick { get => _fleaTick; set { _fleaTick = value; OnPropertyChanged(); } }
    public bool Heartworm { get => _heartworm; set { _heartworm = value; OnPropertyChanged(); } }
    public bool Rabies { get => _rabies; set { _rabies = value; OnPropertyChanged(); } }
    public bool Bordatella { get => _bordatella; set { _bordatella = value; OnPropertyChanged(); } }
    public bool DAPP { get => _dapp; set { _dapp = value; OnPropertyChanged(); } }
    public bool FVRCP { get => _fvrcp; set { _fvrcp = value; OnPropertyChanged(); } }
    public bool Altered { get => _altered; set { _altered = value; OnPropertyChanged(); } }

    public void SetConditions(IReadOnlyList<string> conditions)
    {
        var set = new HashSet<string>(conditions.Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);
        FleaTick = set.Contains("Flea/Tick");
        Heartworm = set.Contains("Heartworm");
        Rabies = set.Contains("Rabies");
        Bordatella = set.Contains("Bordatella") || set.Contains("Bordetella");
        DAPP = set.Contains("DAPP");
        FVRCP = set.Contains("FVRCP");
        Altered = set.Contains("Altered");
    }

    public List<string> GetConditions()
    {
        var list = new List<string>();
        if (FleaTick) list.Add("Flea/Tick");
        if (Heartworm) list.Add("Heartworm");
        if (Rabies) list.Add("Rabies");
        if (Bordatella) list.Add("Bordetella");
        if (DAPP) list.Add("DAPP");
        if (FVRCP) list.Add("FVRCP");
        if (Altered) list.Add("Altered");
        return list;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
