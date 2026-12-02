using BedrockBoot.Standard.Entity.Game;

namespace BedrockBoot.Standard.Interface.ModLoader;

public interface IModsUpdater
{
    public IModsManager ModsManager { get; set; }
    public VersionConfig GameInstance { get; set; }
    public void InitUpdater(VersionConfig gameInstance);
    public void UpdateMods();
}