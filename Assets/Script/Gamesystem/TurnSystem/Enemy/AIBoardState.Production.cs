public partial class AIBoardState
{
    // Own-faction service only. Forecasts never obtain the opposing account or production clock.
    internal SimultaneousRuntime OwnSimultaneousRuntime => _factionState?.Simultaneous;
}
