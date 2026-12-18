using System;
using System.Threading.Tasks;

namespace MajdataEdit_NeoX.Models.Plugin;

public sealed record PluginAction(
    string PluginName,
    string Name,
    Func<string, Task<string>> Transform,
    string? NameKey,
    string? IconKey);
