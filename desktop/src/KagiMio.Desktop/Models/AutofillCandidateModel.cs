namespace KagiMio.Desktop.Models;

public sealed record AutofillCandidateModel(
    string ItemId,
    string DisplayName,
    string Username,
    string AppName,
    bool HasTotp,
    string Initial);
