using Cardinal.Hooks;

namespace Cardinal.Tests;

/// <summary>A tiny header dump written the way UE4SS writes them, quirks and all.</summary>
public sealed class HookIndexTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "CardinalTests", Guid.NewGuid().ToString("N"));
    readonly HookIndex index;

    public HookIndexTests()
    {
        Write("ROD", "ParryDelegateDelegate.h", """
            UDELEGATE(BlueprintCallable) DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(FParryDelegate, URODAbilitySystemComponent*, TargetASC, const FHitResult&, HitResult);
            """);
        Write("ROD", "RODAT_WaitParry.h", """
            UCLASS(Blueprintable)
            class ROD_API URODAT_WaitParry : public UAbilityTask {
                GENERATED_BODY()
            private:
                UPROPERTY(BlueprintAssignable, BlueprintReadWrite, EditAnywhere, meta=(AllowPrivateAccess=true))
                FParryDelegate OnServerOwnerParryDelegate;

                UPROPERTY(BlueprintReadWrite, EditAnywhere, meta=(AllowPrivateAccess=true))
                float Window;

                UPROPERTY(BlueprintAssignable, BlueprintReadWrite, EditAnywhere, meta=(AllowPrivateAccess=true))
                FParryDelegate OnDone;

            public:
                UFUNCTION(BlueprintCallable)
                static URODAT_WaitParry* RODWaitAbilityParry(UGameplayAbility* OwningAbility, bool TriggerOnce);

                UFUNCTION(BlueprintCallable)
                void OnOwnerParry(URODAbilitySystemComponent* TargetASC, const FHitResult& HitResult);

                UFUNCTION(BlueprintCallable, BlueprintPure=false)
                TMap<FName, int32> Counts(const TMap<FName, int32>& In) const;

                UFUNCTION(BlueprintCallable, Exec)
                void SetWeather(FName WeatherID, float RequireTime);

                UFUNCTION(BlueprintCallable, Reliable, Server, WithValidation)
                void ServerParry(URODAbilitySystemComponent* TargetASC, const FHitResult& HitResult);
            };
            """);
        Write("ROD", "RODAnimInterface.h", """
            UINTERFACE(Blueprintable, MinimalAPI)
            class URODAnimInterface : public UInterface {
                GENERATED_BODY()
            };

            class IRODAnimInterface : public IInterface {
                GENERATED_BODY()
            public:
                UFUNCTION(BlueprintCallable, BlueprintNativeEvent)
                bool IsPlayingStopMotion() const;
            };
            """);
        Write("ROD", "RODHero.h", """
            UCLASS(Blueprintable)
            class ROD_API ARODHero : public ACharacter, public IRODAnimInterface {
                GENERATED_BODY()
            public:
                UFUNCTION(BlueprintCallable, BlueprintNativeEvent)
                bool IsPlayingStopMotion() const;

                UFUNCTION(BlueprintCallable, BlueprintPure)
                int32 GetLevel() const;

                UPROPERTY(BlueprintAssignable, BlueprintReadWrite, EditAnywhere, meta=(AllowPrivateAccess=true))
                FCanFinish OnDone;
            };
            """);
        Write("Engine", "Pawn.h", """
            UCLASS(Blueprintable)
            class ENGINE_API UDEPRECATED_PawnAction : public UObject {
                GENERATED_BODY()
            public:
                DECLARE_DYNAMIC_MULTICAST_SPARSE_DELEGATE_OneParam(FWakeSignaturePawnAction, EnterPropertyName, AActor*, Who);
                DECLARE_DYNAMIC_DELEGATE_RetVal_OneParam(bool, FCanFinish, int32, Code);

                UFUNCTION(BlueprintCallable)
                void Finish(int32 Code);
            };
            """);
        index = HookIndex.Load(folder, null);
    }

    void Write(string module, string name, string text)
    {
        var dir = Path.Combine(folder, module, "Public");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), text);
    }

    public void Dispose() => Directory.Delete(folder, true);

    Hook One(string name) => Assert.Single(index.Hooks, h => h.Name == name);

    [Fact]
    public void KindsComeFromTheFlagsUe4ssDidntForce()
    {
        Assert.Equal(HookKind.Function, One("OnOwnerParry").Kind);
        Assert.Equal(HookKind.Function, One("Counts").Kind);
        Assert.Equal(HookKind.Command, One("SetWeather").Kind);
        Assert.Equal(HookKind.Server, One("ServerParry").Kind);
        Assert.Equal(HookKind.Getter, One("GetLevel").Kind);
        Assert.Equal(HookKind.Event, One("IsPlayingStopMotion").Kind);
        Assert.Equal(HookKind.Dispatcher, One("OnServerOwnerParryDelegate").Kind);
        Assert.DoesNotContain(index.Hooks, h => h.Name == "Window");
    }

    [Fact]
    public void PathsAreTheOnesRegisterHookTakes()
    {
        Assert.Equal("/Script/ROD.RODAT_WaitParry:OnOwnerParry", One("OnOwnerParry").Path);
        Assert.Equal("/Script/ROD.RODAnimInterface:IsPlayingStopMotion", One("IsPlayingStopMotion").Path);
        Assert.Equal("/Script/ROD.ParryDelegate__DelegateSignature", One("FParryDelegate").Path);
        Assert.Equal("/Script/Engine.PawnAction:Finish", One("Finish").Path);
        Assert.Equal("/Script/Engine.PawnAction:WakeSignature__DelegateSignature", One("FWakeSignature").Path);
    }

    [Fact]
    public void InterfaceCopiesInImplementingClassesAreDropped() =>
        Assert.DoesNotContain(index.Hooks, h => h.Class == "ARODHero" && h.Name == "IsPlayingStopMotion");

    [Fact]
    public void SignaturesKeepTemplatesWhole()
    {
        Assert.Equal(new[] { "TMap<FName,int32>" }, One("Counts").Types);
        Assert.Equal(new[] { "URODAbilitySystemComponent*", "FHitResult" }, One("FParryDelegate").Types);
        Assert.Equal(new[] { "int32" }, One("FCanFinish").Types);
        Assert.Equal("static URODAT_WaitParry* RODWaitAbilityParry(UGameplayAbility* OwningAbility, bool TriggerOnce)",
            One("RODWaitAbilityParry").Signature);
    }

    [Fact]
    public void HandlersMatchTypeForType()
    {
        var expected = new[] { "OnOwnerParry", "ServerParry" };
        Assert.Equal(expected, index.Handlers("FParryDelegate").Select(h => h.Name));
        Assert.Equal(expected, index.Handlers("onserverownerparrydelegate").Select(h => h.Name));
        Assert.Equal(new[] { "Finish" }, index.Handlers("FCanFinish").Select(h => h.Name));
        Assert.Throws<ArgumentException>(() => index.Handlers("FNope"));
    }

    [Fact]
    public void ARepeatedDispatcherNameIsRefusedButEachOneStillWorks()
    {
        Assert.Throws<ArgumentException>(() => index.Handlers("OnDone"));
        var hero = Assert.Single(index.Hooks, h => h.Name == "OnDone" && h.Class == "ARODHero");
        Assert.Equal(new[] { "Finish" }, index.Handlers(hero).Select(h => h.Name));
        Assert.Equal(new[] { "Finish" }, index.Handlers(hero.Path).Select(h => h.Name));
    }

    [Fact]
    public void FindNeedsEveryWord()
    {
        Assert.Equal(new[] { "FParryDelegate", "OnOwnerParry", "ServerParry" }, index.Find("parry hitresult").Select(h => h.Name));
        Assert.Equal(new[] { "OnOwnerParry" }, index.Find("parry hitresult", HookKind.Function).Select(h => h.Name));
        Assert.Equal(new[] { "SetWeather" }, index.Find("command").Select(h => h.Name));
        Assert.Equal("ROD", index.Hooks[0].Module);
        Assert.Equal("Engine", index.Hooks[^1].Module);
        Assert.Empty(index.Find("   "));
    }
}
