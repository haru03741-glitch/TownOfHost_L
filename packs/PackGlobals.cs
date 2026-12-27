using System.Runtime.CompilerServices;

// L と HM のパックは、共通のパック (Basic) の internal な型も使う
[assembly: InternalsVisibleTo("TOHLPack.L")]
[assembly: InternalsVisibleTo("TOHLPack.HM")]
