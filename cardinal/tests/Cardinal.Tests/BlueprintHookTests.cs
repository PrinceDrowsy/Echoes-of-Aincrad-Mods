using Cardinal.Hooks;

namespace Cardinal.Tests;

[Collection("Game")]
public class BlueprintHookTests(GameFixture fixture)
{
    const string ChainAngler = "/Game/ROD/GameplayAbilities/Avatar/Sword/AxeSkill/ChainAngler/GA_SwordSkill_ChainAngler.GA_SwordSkill_ChainAngler_C";
    const string Hero = "/Game/ROD/Blueprints/Characters/Avatar/Hero/BP_RODWorldHeroCharacter.BP_RODWorldHeroCharacter_C";

    [Fact]
    public void BlueprintsGiveTheirFunctionsWithRealParametersOnly()
    {
        var index = HookIndex.Load(null, fixture.Require());
        Hook At(string path) => Assert.Single(index.Hooks, h => h.Path == path);

        var hit = At(ChainAngler + ":OnHitEnemy");
        Assert.True(hit.Blueprint);
        // Without the header dump there are no U or A prefixes to borrow, so native classes get Unreal's U.
        Assert.Equal(["URODEnemyCharacter*", "FHitResult"], hit.Types);
        // CalcBlowPattern keeps dozens of locals beside its two parameters.
        Assert.Equal("void CalcBlowPattern(UActor* Target, EBlowPattern& Result)", At(ChainAngler + ":CalcBlowPattern").Signature);
        Assert.Equal(HookKind.Event, At(ChainAngler + ":K2_CommitExecute").Kind);

        var dispatcher = At(Hero + ":UiEventHealthChanged");
        Assert.Equal(HookKind.Dispatcher, dispatcher.Kind);
        Assert.Equal(HookKind.Delegate, At(Hero + ":UiEventHealthChanged__DelegateSignature").Kind);
        Assert.True(index.Hooks.Count(h => h.Blueprint) > 10_000, $"only {index.Hooks.Count(h => h.Blueprint)} Blueprint hooks");
    }
}
