using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;
using Kingmaker;
using Kingmaker.BundlesLoading;
using Kingmaker.Visual.Animation;
using Kingmaker.Visual.Animation.Kingmaker;
using SimpleMotion=Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionLocoMotion;
using UnitCharacter=Kingmaker.Visual.CharacterSystem.Character;
using Human=Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionLocoMotionHuman;
using Layer=Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionLocoMotionHuman.CurrentWalkingStyleLayer;
using Attack=Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionHandAttack;
using WeaponStyle=Kingmaker.View.Animation.WeaponAnimationStyle;
using Recoil=Kingmaker.View.Animation.RecoilStrength;
using Alternative=Kingmaker.View.Animation.AnimationAlternativeStyle;
using Speed=Code.Visual.Animation.WalkSpeedType;

using System.Linq;
using Kingmaker.Blueprints.Root;
using Kingmaker.Blueprints.JsonSystem.Converters;
using Kingmaker.EntitySystem.Entities;
using Manager=Kingmaker.Visual.Animation.Kingmaker.UnitAnimationManager;
using Kind=Kingmaker.Visual.Animation.Kingmaker.UnitAnimationType;
using Variant=Kingmaker.Visual.Animation.Kingmaker.Actions.UnitAnimationActionVariantIdle;


namespace CassiaWalkDirect {
 public enum Style { Default,Basic,Cassia,BladeDancer,Aeldari,Argenta,Pasqal,Stella,MutantMale,MutantFemale,Corrupted,SpaceMarine,Harlequin,HumanMale,HumanFemale,BladeDancerMale,BladeDancerFemale,Mutant }
 public sealed class Profile {
  public string Campaign,Unit;
  public Style Walk,Run,Standing,Timed,Combat;
  public bool StandardRunSpeed;
  public int Code(){return (int)Walk|((int)Run<<5)|((int)Standing<<10)|((int)Timed<<15)|((int)Combat<<20)|(StandardRunSpeed?1<<25:0);}
  // Legacy choices resolve once when their character is available.
  public bool MigrateChoices(bool female){
   int before=Code();
   if(Standing==Style.Basic)Standing=female?Style.HumanFemale:Style.HumanMale;
   if(Combat==Style.Basic)Combat=female?Style.HumanFemale:Style.HumanMale;
   if(Combat==Style.BladeDancer)Combat=female?Style.BladeDancerFemale:Style.BladeDancerMale;
   if(Timed==Style.BladeDancer)Timed=Style.BladeDancerFemale;
   if(Run==Style.MutantMale||Run==Style.MutantFemale)Run=Style.Mutant;
   return before!=Code();
  }
 }

 public sealed class Settings:UnityModManager.ModSettings {
  // Earlier versions stored global Rogue Trader preferences. Use those as
  // the initial choices for the protagonist only. Explicit Default rows persist.
  public bool UseCassiaWalk,UseCassiaRun,UseCassiaIdle,UseCassiaVariants;
  public List<Profile> Profiles=new List<Profile>();
  public override void Save(UnityModManager.ModEntry e){Save(this,e);}
  public Profile Find(string campaign,string id,bool leader,bool create){
   foreach(var p in Profiles)if(p.Campaign==campaign&&p.Unit==id)return p;
   if(!create && !(leader&&(UseCassiaWalk||UseCassiaRun||UseCassiaIdle||UseCassiaVariants)))return null;
   var q=new Profile{Campaign=campaign,Unit=id};
   if(leader){
    if(UseCassiaWalk)q.Walk=Style.Cassia;
    if(UseCassiaRun)q.Run=Style.Cassia;
    if(UseCassiaIdle)q.Standing=Style.Cassia;
    if(UseCassiaVariants)q.Timed=Style.Cassia;
   }
   Profiles.Add(q);return q;
  }
 }
 public static class Main {
  static Settings settings;
  static UnityModManager.ModEntry entry;
  static bool enabled=true;
  static AssetBundle bundle;
  static Layer walk,run,argentaWalk,argentaRun;
  static AnimationClipWrapper idle,femaleIdle,argentaIdle;
  static AnimationSet maleBlade,femaleBlade;
  static List<AnimationClipWrapper> cassia,knives;
  static readonly HashSet<string> errors=new HashSet<string>();
  static void Error(Exception ex){if(errors.Add(ex.Message))entry.Logger.Error(ex.ToString());}
  static readonly MethodInfo reset=AccessTools.Method(typeof(Manager),"ResetLocoMotion");
  static readonly FieldInfo micro=AccessTools.Field(typeof(Manager),"m_MicroIdle");

  static float next;
  public static bool Load(UnityModManager.ModEntry mod){
   entry=mod;settings=UnityModManager.ModSettings.Load<Settings>(mod)??new Settings();
   var h=new Harmony(mod.Info.Id);
   try{
    if(reset==null||micro==null)throw new MissingMemberException("Animation manager layout changed");
    h.Patch(AccessTools.DeclaredMethod(typeof(Manager),"GetAction",new[]{typeof(Kind)}),postfix:new HarmonyMethod(typeof(Main),"ActionFor"));
    h.Patch(AccessTools.DeclaredMethod(typeof(Variant),"OnStart"),transpiler:new HarmonyMethod(typeof(Main),"InjectVariants"));
    h.Patch(AccessTools.DeclaredMethod(typeof(Human),"GetMovementSpeed"),transpiler:new HarmonyMethod(typeof(Main),"InjectSpeed"));
    PatchZealot(h);
    var gait=new HarmonyMethod(typeof(Main),"Inject");
    var combat=new HarmonyMethod(typeof(Main),"InjectCombat");
    foreach(var name in new[]{"OnUpdate","SelectClip","UpdateCurrentClips"}){
     var target=AccessTools.DeclaredMethod(typeof(Human),name);
     h.Patch(target,transpiler:combat);
     if(name!="UpdateCurrentClips")h.Patch(target,transpiler:gait,postfix:name=="SelectClip"?new HarmonyMethod(typeof(Main),"ApplyStanding"):null);
    }
    mod.OnGUI=Draw;mod.OnSaveGUI=e=>settings.Save(e);
    mod.OnUpdate=(e,dt)=>{if(Time.realtimeSinceStartup>=next){next=Time.realtimeSinceStartup+0.6f;try{Sync();}catch(Exception ex){Error(ex);}}};
    mod.OnToggle=(e,on)=>{enabled=on;next=0;if(!on)Clear();return true;};
    return true;
   }catch(Exception ex){h.UnpatchAll(mod.Info.Id);Error(ex);return false;}
  }
  static AnimationClipWrapper Clip(string id,string name){
   if(!bundle)bundle=BundlesLoadService.Instance.RequestBundle("humananimation.animations");
   if(!bundle)throw new InvalidOperationException("Human animation bundle unavailable");
   var clip=bundle.LoadAsset<AnimationClipWrapper>(id);
   if(!Valid(clip)||clip.name!=name)throw new InvalidOperationException("Missing "+name+" ("+id+")");
   entry.Logger.Log("Resolved "+name);
   return clip;
  }
  static bool Valid(AnimationClipWrapper c){return c && c.AnimationClip;}
  static bool Ready(Layer l){return l!=null && Valid(l.Clip) && Valid(l.In) && Valid(l.Out);}
  const string Prefix="Cassia_1H_Freehands_MHA_LoMo_";
  static Layer LoadWalk(){
   const string p=Prefix+"Walk_Noncombat_speed_";
   return new Layer {
    In=Clip("3dece1fb05ef9714ba97485f49593228",p+"1,346_In"),
    Clip=Clip("9abaead12e48ab74e888f45b70cf4523",p+"1,5"),
    Out=Clip("0206781fb28bf0843842afd58638013b",p+"1,071_Out"),
    InSpeed=1.346f,Speed=1.5f,OutSpeed=1.071f,OutDistance=1f,
    InCurve=new AnimationCurve(),OutCurve=new AnimationCurve()
   };
  }
  static Layer LoadRun(){
   const string p=Prefix+"Run_Noncombat_speed_";
   return new Layer {
    In=Clip("1a4f0f23ec250a245a686ca1a9df07d5",p+"3,144_In"),
    Clip=Clip("34ac53e67e743644badfbb7fa3ade241",p+"6"),
    Out=Clip("ac2a0aba4f6a1fc4aba87d449362866b",p+"1,7_Out"),
    InSpeed=3.144f,Speed=6f,OutSpeed=1.7f,OutDistance=1.7f,
    InCurve=new AnimationCurve(),OutCurve=new AnimationCurve()
   };
  }
  static IEnumerable<CodeInstruction> InjectVariants(IEnumerable<CodeInstruction> instructions,MethodBase original){
   var code=new List<CodeInstruction>(instructions);
   if(original.GetMethodBody().LocalVariables[1].LocalType!=typeof(List<AnimationClipWrapper>))
    throw new InvalidOperationException("Unexpected idle candidate list");
   int hits=0;
   for(int j=0;j<code.Count;j++){
    var i=code[j];
    if(j+3<code.Count && i.opcode==OpCodes.Ldloc_1 &&
       (code[j+1].opcode==OpCodes.Brfalse_S||code[j+1].opcode==OpCodes.Brfalse) &&
       code[j+2].opcode==OpCodes.Ldloc_1 &&
       code[j+3].Calls(AccessTools.PropertyGetter(typeof(List<AnimationClipWrapper>),"Count"))){
     hits++;
     yield return i;
     yield return new CodeInstruction(OpCodes.Ldarg_1);
     yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Main),"Variants"));
     yield return new CodeInstruction(OpCodes.Stloc_1);
     yield return new CodeInstruction(OpCodes.Ldloc_1);
    }else yield return i;
   }
   if(hits!=1)throw new InvalidOperationException("Unexpected variant idle selection");
  }
  // Load the shared assets directly, even before either companion joins.
  static AnimationSet eldar,femaleStandard;
  static AnimationSet Resolve(ref AnimationSet cache,string bundleName,string guid,string expected){
   if(cache)return cache;
   var set=Resources.FindObjectsOfTypeAll<AnimationSet>().FirstOrDefault(x=>x.name==expected);
   if(!set){
    var b=BundlesLoadService.Instance.RequestBundle(bundleName);
    set=b?b.LoadAsset<AnimationSet>(guid):null;
   }
   if(!set||set.name!=expected)
    throw new InvalidOperationException("Cannot resolve "+expected);
   entry.Logger.Log("Resolved "+expected);
   return cache=set;
  }
  static AnimationSet Eldar(){
   return Resolve(ref eldar,"generic_objects_corpses.worldart","9f3fae79ad488f547ad1ce9df1e1a470","Eldar_AnimationSet");
  }
  static Human EldarMotion(){
   return (Human)Eldar().GetAction(Kind.LocoMotion);
  }
  static AnimationSet FemaleStandard(){
   return Resolve(ref femaleStandard,"435225b203dcbce45951f269a7f941c5.unit","186746a6bd0cbbc4b9d5c6daef3785f7","Human_Female_AnimationSet");
  }
  static AnimationSet Blade(bool female){
   var set=female?femaleBlade:maleBlade;
   if(set)return set;
   string id=female?"985c0d0298c597c4082d61c52384abce":"3821b6f112ddc784697335c155bf2ac0";
   string name=female?"Human_Reaper_Female_AnimationSet":"Human_Reaper_AnimationSet";
   var assets=UnityObjectConverter.AssetList;
   if(assets){try{set=assets.Get(id,11400000) as AnimationSet;}catch(Exception ex){Error(ex);}}
   if(!set)set=Resources.FindObjectsOfTypeAll<AnimationSet>().FirstOrDefault(x=>x.name==name);
   if(!set || set.name!=name)throw new InvalidOperationException("Cannot resolve "+name);
   if(female)femaleBlade=set;else maleBlade=set;
   return set;
  }
  static readonly Dictionary<Style,AnimationSet> extraSets=new Dictionary<Style,AnimationSet>();
  static AnimationSet ExtraSet(Style style){
   AnimationSet set;
   if(extraSets.TryGetValue(style,out set)&&set)return set;
   switch(style){
    case Style.Pasqal:
     set=PrefabSet("91fae312289b3a64bab74c69f5856b3e","Human_Pasqal_AnimationSet");break;
    case Style.Mutant:
    case Style.MutantMale:
     set=PrefabSet("0c576645bd38cdd4e98cb03d446a9c34","MutantHuman_AnimationSet");break;
    case Style.MutantFemale:
     set=PrefabSet("12cd4a7f846d4ee4c9cd93ae032c5b7b","MutantHuman_Female_AnimationSet");break;
    case Style.Corrupted:
     set=Resolve(ref set,"8284032af5119024d8370ada45e68aab.unit","1ba525967c8fa7641ac21820aa2754dc","HumanCorrupted_AnimationSet");break;
    case Style.SpaceMarine:
     set=Resolve(ref set,"a1216e28aaadc054da277e481f1549ac.unit","57f98fd185b0a6a43951d95fe8cdfcdc","SpaceMarine_AnimationSet");break;
    case Style.Harlequin:
     set=Resolve(ref set,"6a0b9344f8f957642ad6604104dec02f.unit","992cfb36f4cc5f54f878943e82186a55","DrukhariHarlequin_AnimationSet");break;
    default:throw new ArgumentOutOfRangeException(nameof(style),style,"No additional animation set");
   }
   return extraSets[style]=set;
  }
  static AnimationSet PrefabSet(string prefabId,string expected){
   var loaded=Resources.FindObjectsOfTypeAll<AnimationSet>().FirstOrDefault(set=>set.name==expected);
   if(loaded)return loaded;
   var bundle=BundlesLoadService.Instance.RequestBundle(prefabId+".unit");
   var prefab=bundle?bundle.LoadAsset<GameObject>(prefabId):null;
   if(prefab){
    foreach(var character in prefab.GetComponentsInChildren<UnitCharacter>(true)){
     var set=character.OverrideAnimationSet;
     if(set&&set.name==expected)return set;
    }
   }
   throw new InvalidOperationException("Cannot resolve "+expected);
  }
  static bool HasExtraMotion(Style style){
   return style==Style.Pasqal||style==Style.Mutant||style==Style.MutantMale||style==Style.MutantFemale||
          style==Style.Corrupted||style==Style.SpaceMarine;
  }
  static Layer ExtraGait(Style style,bool running){
   var motion=ExtraSet(style).GetAction(Kind.LocoMotion);
   if(motion is Human human){
    var gait=running?human.NonCombatWalk.Run:human.NonCombatWalk.Walking;
    if(gait!=null&&Valid(gait.Clip))return gait;
   }
   if(style==Style.Corrupted && motion is SimpleMotion simple){
    // This set supplies loops without walk/run start or stop clips.
    var layer=simple.NonCombatWalk;
    return new Layer{
     Clip=running?layer.Run:layer.Walking,
     Speed=running?layer.RunSpeed:layer.WalkingSpeed,
     InCurve=new AnimationCurve(),OutCurve=new AnimationCurve()
    };
   }
   throw new InvalidOperationException("Missing locomotion for "+style);
  }
  static AnimationClipWrapper ExtraStanding(Style style){
   var motion=ExtraSet(style).GetAction(Kind.LocoMotion);
   if(motion is Human human)return human.NonCombatIdle;
   if(style==Style.Corrupted && motion is SimpleMotion simple)return simple.NonCombatIdle;
   throw new InvalidOperationException("Missing standing idle for "+style);
  }
  static List<AnimationClipWrapper> argentaTimed,stellaTimed;
  static List<AnimationClipWrapper> ExtraTimed(Style style){
   switch(style){
    case Style.Argenta:
     if(argentaTimed==null||!argentaTimed.All(Valid))argentaTimed=new List<AnimationClipWrapper>{
      Clip("2036d1b7fba035c42ab4af61880b28b0","Female_Ambient_Aquila_Priest"),
      Clip("fa0cab865cd2141469d681e6726dee36","Monk_WarmUp"),
      Clip("e7b8a7946136f634093cdad9bc3f2889","Ambient_Confident_LookAround")
     };
     return argentaTimed;
    case Style.Stella:
     if(stellaTimed==null||!stellaTimed.All(Valid))stellaTimed=new List<AnimationClipWrapper>{
      Clip("af96e92c186569d4e98c706b20664a3d","Female_Stella_VarianIdle_v1"),
      Clip("8204da8be35195947912a9ff5747fcb0","Female_Stella_VarianIdle_v2"),
      Clip("0b95b694540def941aeed9ad6263cb70","Female_Stella_VarianIdle_v3"),
      Clip("e4a76b072953192409ca9d6dfc98dfbd","Female_Stella_VarianIdle_v4"),
      Clip("1bf162fb49bb1dd428444d6c7c691ec6","Female_Stella_VarianIdle_v5")
     };
     return stellaTimed;
    default:
     var action=ExtraSet(style).GetAction(Kind.VariantIdle) as Variant;
     var clips=action && action.ClipWrappers!=null?action.ClipWrappers.Where(Valid).Distinct().ToList():null;
     if(clips==null||clips.Count==0)throw new InvalidOperationException("Missing timed idles for "+style);
     return clips;
   }
  }
  static List<AnimationClipWrapper> Timed(Style style,AnimationSet basic){
   if(style==Style.Default)return null;
   if(style==Style.Basic||style==Style.Aeldari){
    var action=(style==Style.Aeldari?Eldar():basic).GetAction(Kind.VariantIdle) as Variant;
    var clips=action && action.ClipWrappers!=null?action.ClipWrappers.Where(Valid).ToList():new List<AnimationClipWrapper>();
    if(style==Style.Aeldari&&clips.Count==0)throw new InvalidOperationException("Missing Aeldari occasional idles");
    return clips;
   }
   if(style==Style.Cassia){
    const string p="Cassia_NonCombat_VariantIdle_v";
    if(cassia==null||!cassia.All(Valid))cassia=new List<AnimationClipWrapper>{
     Clip("30cec5e13a128a547b00427cea917d13",p+"1"),
     Clip("eeecb2c3749e5f74e9a31a62604b260c",p+"2"),
     Clip("e965e7065d4a5fd4ba06a8da55b64443",p+"3")};
    return cassia;
   }
   if(style!=Style.BladeDancerFemale)return ExtraTimed(style);
   const string k="Human_Female_Ambient_PlayingKnife_v";
   if(knives==null||!knives.All(Valid))knives=new List<AnimationClipWrapper>{
    Clip("be54f3c5ddb27744a933b949a5ffbd75",k+"1"),
    Clip("bdb098c54a92d2e42a44e01e96003328",k+"2"),
    Clip("5eb29bf8cd2edff498175c89071afaf5",k+"3")};
   return knives;
  }
  const string ArgentaPrefix="Argenta_1H_Freehands_MHA_LoMo_";
  static Layer LoadArgentaWalk(){
   const string p=ArgentaPrefix+"Walk_Noncombat_speed_";
   return new Layer{
    In=Clip("2d536b3d505c8054197dbf2997af1570",p+"1,346_In"),
    Clip=Clip("edc082b9a3f02124e8518b4b8ad2bf8f",p+"1,5"),
    Out=Clip("f6fbae0171ec38b449057184699afe33",p+"1,071_Out"),
    InSpeed=1.346f,Speed=1.5f,OutSpeed=1.071f,OutDistance=1f,
    InCurve=new AnimationCurve(),OutCurve=new AnimationCurve()
   };
  }
  static Layer LoadArgentaRun(){
   const string p=ArgentaPrefix+"Run_Noncombat_speed_";
   return new Layer{
    In=Clip("373715f868338224081c15e2bb53626e",p+"3,144_In"),
    Clip=Clip("c596d78af33cd5043a962c6d3d3bf014",ArgentaPrefix+"Run_NonCombat_speed_6"),
    Out=Clip("5202829c81ddcad40a6a5dbb8d8e3d24",p+"1,7_Out"),
    InSpeed=3.144f,Speed=6f,OutSpeed=1.7f,OutDistance=1.7f,
    InCurve=new AnimationCurve(),OutCurve=new AnimationCurve()
   };
  }
  static Layer Gait(Style s,bool running,Layer native,Layer basic){
   if(HasExtraMotion(s))return ExtraGait(s,running);
   if(s==Style.Argenta){
    if(running){if(!Ready(argentaRun))argentaRun=LoadArgentaRun();return argentaRun;}
    if(!Ready(argentaWalk))argentaWalk=LoadArgentaWalk();
    return argentaWalk;
   }
   if(s==Style.Aeldari)return running?EldarMotion().NonCombatWalk.Run:EldarMotion().NonCombatWalk.Walking;
   if(s==Style.Basic)return basic;
   if(s!=Style.Cassia)return native;
   if(running){if(!Ready(run))run=LoadRun();return run;}
   if(!Ready(walk))walk=LoadWalk();return walk;
  }
  static AnimationClipWrapper Standing(Style s,Human native,Human basic){
   if(HasExtraMotion(s))return ExtraStanding(s);
   if(s==Style.Cassia){
    if(!Valid(idle))idle=Clip("7cbf0f1579aba684b99cf769f1600561",Prefix+"Idle_NonCombat");
    return idle;
   }
   if(s==Style.Argenta){
    if(!Valid(argentaIdle))argentaIdle=Clip("457ccf2cc5b20d94f9eb4d59a8be5eae",ArgentaPrefix+"Idle_NonCombat");
    return argentaIdle;
   }
   if(s==Style.Aeldari)return EldarMotion().NonCombatIdle;
   if(s==Style.HumanMale)return basic.NonCombatIdle;
   if(s!=Style.HumanFemale)return native.NonCombatIdle;
   if(!Valid(femaleIdle))femaleIdle=Clip("3258f0787e89f35489fc71497ad569e3","Female_1H_Freehands_MHA_LoMo_Idle_NonCombat");
   return femaleIdle;
  }
  sealed class Live {
   public string campaign,id;
   public int code;
   public bool standardRunSpeed;
   public AnimationSet source,combat,aeldariFallback;
   public Human combatMotion,basicMotion;
   public AnimationSet basicCombat,cachedCombat;
   public Style combatStyle;
   public Layer walking,running;
   public AnimationClipWrapper standing;
   public List<AnimationClipWrapper> timed;

  }
  static readonly Dictionary<Manager,Live> live=new Dictionary<Manager,Live>();
  static Live Build(Profile p,AnimationSet source,bool female){
   var basic=BlueprintRoot.Instance.HumanAnimationSet;
   var native=source.GetAction(Kind.LocoMotion) as Human;
   var standard=basic.GetAction(Kind.LocoMotion) as Human;
   if(!native||!standard)throw new InvalidOperationException("Requires human locomotion.");
   AnimationSet combat;
   switch(p.Combat){
    case Style.HumanMale:combat=basic;break;
    case Style.HumanFemale:combat=FemaleStandard();break;
    case Style.BladeDancerMale:
    case Style.BladeDancerFemale:combat=Blade(p.Combat==Style.BladeDancerFemale);break;
    case Style.Aeldari:combat=Eldar();break;
    case Style.SpaceMarine:
    case Style.Harlequin:
    case Style.Pasqal:combat=ExtraSet(p.Combat);break;
    default:combat=null;break;
   }
   var basis=combat?combat.GetAction(Kind.LocoMotion) as Human:native;
   if(!basis)throw new InvalidOperationException("Missing combat locomotion");
   var result=new Live{campaign=p.Campaign,id=p.Unit,code=p.Code(),standardRunSpeed=p.StandardRunSpeed,source=source,combat=combat,timed=Timed(p.Timed,basic)};
   if(p.Combat==Style.Aeldari||p.Combat==Style.Harlequin||p.Combat==Style.SpaceMarine){
    result.basicCombat=female?FemaleStandard():basic;
    result.basicMotion=result.basicCombat.GetAction(Kind.LocoMotion) as Human;
    if(!result.basicMotion)throw new InvalidOperationException("Missing standard combat locomotion");
   }
   if(p.Combat==Style.Harlequin)result.aeldariFallback=Eldar();
   result.combatStyle=p.Combat;
   result.combatMotion=combat&&p.Combat!=Style.Pasqal?basis:null;
   // A null override always passes through the game's current choice.
   result.walking=Gait(p.Walk,false,null,standard.NonCombatWalk.Walking);
   result.running=Gait(p.Run,true,null,standard.NonCombatWalk.Run);
   if(p.Standing!=Style.Default)result.standing=Standing(p.Standing,native,standard);
   return result;
  }
  static Live For(UnitAnimationActionHandle handle){
   if(!enabled||handle==null)return null;
   var m=handle.Manager;Live s;
   return m&&!m.IsInDollRoom&&live.TryGetValue(m,out s)&&m.AnimationSet==s.source?s:null;
  }
  static Layer Choose(Layer normal,Speed gait,UnitAnimationActionHandle handle,bool combat){
   if(combat || normal==null || (gait!=Speed.Walk&&gait!=Speed.Run))return normal;
   var s=For(handle);
   if(s==null||handle.Manager.IsInCombat)return normal;
   return (gait==Speed.Walk?s.walking:s.running)??normal;
  }
  // Only the steady movement branch reads Layer.Speed here. The separate
  // acceleration and stopping paths retain the original curves and timing.
  static IEnumerable<CodeInstruction> InjectSpeed(IEnumerable<CodeInstruction> instructions,MethodBase original){
   var args=original.GetParameters();
   if(!original.IsStatic||args.Length!=3||args[1].ParameterType!=typeof(UnitAnimationActionHandle)||args[2].ParameterType!=typeof(Layer))
    throw new InvalidOperationException("Unexpected movement speed method");
   var combat=AccessTools.Field(args[0].ParameterType,"InCombat");
   if(combat==null||combat.FieldType!=typeof(bool))throw new MissingFieldException("InCombat");
   var field=AccessTools.Field(typeof(Layer),"Speed");
   int count=0;
   foreach(var i in instructions){
    yield return i;
    if(!i.LoadsField(field))continue;
    count++;
    yield return new CodeInstruction(OpCodes.Ldarg_1);
    yield return new CodeInstruction(OpCodes.Ldarg_0);
    yield return new CodeInstruction(OpCodes.Ldfld,combat);
    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Main),"RunSpeed"));
   }
   if(count!=1)throw new InvalidOperationException("Expected one steady movement speed read");
  }
  static float RunSpeed(float original,UnitAnimationActionHandle handle,bool combat){
   var s=For(handle);
   if(s==null)return original;
   var m=handle.Manager;
   return SelectSpeed(original,m.WalkSpeedType,combat||m.IsInCombat,s.standardRunSpeed);
  }
  static float SelectSpeed(float original,Speed gait,bool combat,bool standard){
   return standard&&!combat&&gait==Speed.Run?7f:original;
  }
  static void ApplyStanding(Human __instance,UnitAnimationActionHandle __0,ref AnimationClipWrapper __result){
   if(!__result||__result!=__instance.NonCombatIdle)return;
   var s=For(__0);
   if(s!=null&&s.standing&&!__0.Manager.IsInCombat)__result=s.standing;
  }
  // Redirect only reads of armed movement, combat stance and the combat hand mask.
  // Never replace a shared locomotion action or snapshot its noncombat defaults.
  static bool IsHammer(WeaponStyle style){
   return style==WeaponStyle.OneHandedHammer || style==WeaponStyle.TwoHandedHammer;
  }
  static bool NeedsBasicCombat(Style choice,WeaponStyle main,WeaponStyle off){
   return (choice==Style.Aeldari||choice==Style.Harlequin||choice==Style.SpaceMarine) && (IsHammer(main)||IsHammer(off));
  }
  // Read the active styles at selection time so a swap works before the next roster update.
  static bool UseBasic(Live profile,Manager manager){
   return profile.basicCombat &&
    NeedsBasicCombat(profile.combatStyle,manager.ActiveMainHandWeaponStyle,manager.ActiveOffHandWeaponStyle);
  }
  static AnimationSet ActiveCombat(Live profile,Manager manager){
   if(profile==null)return null;
   return UseBasic(profile,manager)?profile.basicCombat:profile.combat;
  }
  static Human CombatSource(Human original,UnitAnimationActionHandle handle){
   var s=For(handle);
   if(s==null||!s.combatMotion||!handle.Manager.IsInCombat)return original;
   return UseBasic(s,handle.Manager)?s.basicMotion:s.combatMotion;
  }
  static IEnumerable<CodeInstruction> InjectCombat(IEnumerable<CodeInstruction> instructions,MethodBase original){
   if(original.GetParameters()[0].ParameterType!=typeof(UnitAnimationActionHandle))throw new InvalidOperationException("Unexpected animation handle");
   int count=0;
   foreach(var i in instructions){
    var field=i.operand as FieldInfo;
    if(i.opcode==OpCodes.Ldfld && field!=null && field.DeclaringType==typeof(Human) &&
       (field.Name=="CombatWalk"||field.Name=="CombatIdle"||field.Name=="OffHandMask")){
     count++;
     var arg=new CodeInstruction(OpCodes.Ldarg_1);
     arg.labels.AddRange(i.labels);i.labels.Clear();
     yield return arg;
     yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Main),"CombatSource"));
    }
    yield return i;
   }
   if(count==0)throw new InvalidOperationException("Missing combat fields in "+original.Name);
  }
  static IEnumerable<CodeInstruction> Inject(IEnumerable<CodeInstruction> instructions,ILGenerator generator,MethodBase original){
   var locals=original.GetMethodBody().LocalVariables;
   if(locals.Count<2 || locals[1].LocalType.Name!="ActionData" ||
      original.GetParameters()[0].ParameterType!=typeof(UnitAnimationActionHandle))
    throw new InvalidOperationException("Unexpected animation method layout: "+original);
   var combat=AccessTools.Field(locals[1].LocalType,"InCombat");
   if(combat==null || combat.FieldType!=typeof(bool))throw new InvalidOperationException("Missing combat state");
   var select=AccessTools.DeclaredMethod(typeof(Human),"SelectWalkingStyleLayer");
   var speed=generator.DeclareLocal(typeof(Speed));
   int count=0;
   foreach(var i in instructions){
    if(!i.Calls(select)){yield return i;continue;}
    count++;
    var dup=new CodeInstruction(OpCodes.Dup);
    dup.labels.AddRange(i.labels);i.labels.Clear();
    yield return dup;
    yield return new CodeInstruction(OpCodes.Stloc,speed);
    yield return i;
    yield return new CodeInstruction(OpCodes.Ldloc,speed);
    yield return new CodeInstruction(OpCodes.Ldarg_1);
    yield return new CodeInstruction(OpCodes.Ldloc_1);
    yield return new CodeInstruction(OpCodes.Ldfld,combat);
    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Main),"Choose"));
   }
   if(count!=1)throw new InvalidOperationException("Expected one gait selection in "+original);
  }
  internal static void PatchZealot(Harmony harmony){
   var patch=new HarmonyMethod(typeof(Main),nameof(InjectAttackSettings));
   foreach(string method in new[]{"GetReadyVariant","GetAttackVariant","GetUnreadyVariant","GetVariantsCount","OnStart"})
    harmony.Patch(AccessTools.DeclaredMethod(typeof(Attack),method),transpiler:patch);
  }

  static bool NeedsHumanAttack(Style combat,Alternative variant){
   if(combat!=Style.BladeDancerMale && combat!=Style.BladeDancerFemale && combat!=Style.Aeldari && combat!=Style.Harlequin && combat!=Style.SpaceMarine)return false;
   return variant==Alternative.ZealousThrow || variant==Alternative.ZealousThrowDual ||
          variant==Alternative.ZealotShattering || variant==Alternative.ZealotShatteringDual;
  }

  static IReadOnlyList<Attack.ClipSettings> RequestedAttackClips(Attack.AttackVariantSettings settings,
      Alternative alternative,Recoil recoil,bool corner){
   if(settings==null)return null;
   if(alternative!=Alternative.None){
    settings=settings.AlternativeAnimations?.FirstOrDefault(option=>option!=null&&option.Style==alternative)?.Settings;
    if(settings==null)return null;
   }
   if(corner){
    // The game can substitute a basic swing here. Check for the authored corner clip first.
    return recoil==Recoil.MeleeAOE?settings.MeleeCornerAOEAttack:settings.MeleeCornerAttack;
   }
   return settings.GetAttackVariantsList(recoil,false);
  }

  static Attack.WeaponStyleSettings WeaponAttack(Attack action,WeaponStyle style){
   return action?action.Settings?.FirstOrDefault(setting=>setting!=null&&setting.Style==style):null;
  }

  static bool HasMatchingAttack(Attack.WeaponStyleSettings weapon,UnitAnimationActionHandle handle,bool burst){
   if(weapon==null)return false;
   var clips=RequestedAttackClips(burst?weapon.Burst:weapon.Single,
    handle.AlternativeStyle,handle.Recoil,handle.IsCornerAttack);
   return clips!=null&&clips.Any(clip=>clip!=null&&Valid(clip.ClipWrapper));
  }

  static Attack HarlequinAttack(Attack current,UnitAnimationActionHandle handle,Live profile,Attack human){
   var manager=handle.Manager;
   // Match the gear and burst/step-out branch used by the game's attack selector.
   bool burst=handle.IsBurst||handle.NeedPreparingForShooting||
    (manager.NeedStepOut&&(int)manager.StepOutDirectionAnimationType!=0);
   var aeldari=profile.aeldariFallback?profile.aeldariFallback.GetAction(current.Type) as Attack:null;
   var ownWeapon=WeaponAttack(current,handle.AttackWeaponStyle);
   var eldarWeapon=WeaponAttack(aeldari,handle.AttackWeaponStyle);
   var humanWeapon=WeaponAttack(human,handle.AttackWeaponStyle);
   if(HasMatchingAttack(ownWeapon,handle,burst))return current;
   if(HasMatchingAttack(eldarWeapon,handle,burst))return aeldari;
   if(HasMatchingAttack(humanWeapon,handle,burst))return human;
   if(NeedsHumanAttack(Style.Harlequin,handle.AlternativeStyle)&&humanWeapon!=null)return human;
   // If the exact variant is absent everywhere, let the game's recoil and pose
   // fallbacks operate on the first action containing the weapon style.
   if(ownWeapon!=null)return current;
   if(eldarWeapon!=null)return aeldari;
   return humanWeapon!=null?human:current;
  }

  static Attack AttackSettings(Attack current,UnitAnimationActionHandle handle){
   if(!enabled || handle==null)return current;
   var profile=For(handle);
   if(profile==null)return current;
   bool harlequin=profile.combatStyle==Style.Harlequin;
   if(!harlequin&&!NeedsHumanAttack(profile.combatStyle,handle.AlternativeStyle))return current;
   // Only redirect our own replacement. Full Human hammer fallback takes precedence.
   var hand=current.Type;
   if(!profile.combat || profile.combat.GetAction(hand)!=current)return current;
   var standard=BlueprintRoot.Instance.HumanAnimationSet.GetAction(hand) as Attack;
   if(harlequin)return HarlequinAttack(current,handle,profile,standard);
   return standard?standard:current;
  }

  // The ability sets AlternativeStyle after the manager selects the action.
  // Read the matching settings when building the sequence, including its off-hand pose.
  // The handle, action identity and shared animation assets stay intact.
  static IEnumerable<CodeInstruction> InjectAttackSettings(IEnumerable<CodeInstruction> instructions,MethodBase original){
   var args=original.GetParameters();
   if(original.IsStatic || args.Length==0 || args[0].ParameterType!=typeof(UnitAnimationActionHandle))
    throw new InvalidOperationException("Unexpected hand attack signature in "+original.Name);
   string fieldName=original.Name=="OnStart"?"m_OffHandSettings":"m_Settings";
   var field=AccessTools.Field(typeof(Attack),fieldName);
   int hits=0;
   foreach(var instruction in instructions){
    if(instruction.opcode==OpCodes.Ldfld && field!=null && field.Equals(instruction.operand)){
     var handle=new CodeInstruction(OpCodes.Ldarg_1);
     handle.labels.AddRange(instruction.labels);
     instruction.labels.Clear();
     yield return handle;
     yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Main),nameof(AttackSettings)));
     hits++;
    }
    yield return instruction;
   }
   if(hits==0)throw new InvalidOperationException("Missing attack settings in "+original.Name);
  }
  static bool CombatAction(Kind kind){
   switch(kind){
    case Kind.MainHandAttack:case Kind.OffHandAttack:case Kind.MainHandEquip:case Kind.OffHandEquip:
    case Kind.MainHandUnequip:case Kind.OffHandUnequip:case Kind.CastSpell:case Kind.MicroIdle:
    case Kind.Hit:case Kind.Stunned:case Kind.ForceMove:case Kind.Reload:case Kind.Cover:
    case Kind.Parry:case Kind.Jump:case Kind.Block:case Kind.HookPulling:case Kind.HookPulled:
    case Kind.JumpAugment:return true;
    default:return false;
   }
  }
  static void ActionFor(Manager __instance,Kind __0,ref UnitAnimationAction __result){
   Live s;
   if(!enabled||__instance.IsInDollRoom||!live.TryGetValue(__instance,out s)||__instance.AnimationSet!=s.source)return;

   if(s.combat && CombatAction(__0) && (s.combatStyle!=Style.Pasqal||__0==Kind.Reload)){
    var replacement=ActiveCombat(s,__instance).GetAction(__0);
    if(replacement)__result=replacement;
   }
  }
  static List<AnimationClipWrapper> Variants(List<AnimationClipWrapper> normal,UnitAnimationActionHandle handle){
   Live s;var m=handle.Manager;
   if(!enabled||!m||m.IsInCombat||m.IsInDollRoom||!live.TryGetValue(m,out s)||m.AnimationSet!=s.source)return normal;
   return s.timed??normal;
  }
  static void Refresh(Manager m,Live old,Live current){
   if(!m)return;
   // Refresh only the affected cached choices. The game owns the idle timer.
   var active=ActiveCombat(current,m);
   bool combatChanged=old?.cachedCombat!=active;
   if(combatChanged)micro.SetValue(m,m.GetAction(Kind.MicroIdle));
   if((combatChanged&&m.IsInCombat)||(!m.IsInCombat&&old?.standing!=current?.standing))
    reset.Invoke(m,null);
   if(current!=null)current.cachedCombat=active;
  }
  static void Remove(Manager m){
   Live old;if(!live.TryGetValue(m,out old))return;
   live.Remove(m);
   try{Refresh(m,old,null);}catch(Exception ex){Error(ex);}
  }
  static void Clear(){foreach(var m in live.Keys.ToArray())Remove(m);}
  static readonly Dictionary<string,string> notices=new Dictionary<string,string>();
  static readonly HashSet<Manager> present=new HashSet<Manager>();
  static readonly Dictionary<string,float> retry=new Dictionary<string,float>();
  static string campaign,selected;
  static readonly List<BaseUnitEntity> party=new List<BaseUnitEntity>(),roster=new List<BaseUnitEntity>();
  static void Add(BaseUnitEntity unit,bool active){
   if(unit==null||string.IsNullOrEmpty(unit.UniqueId))return;
   if(!roster.Contains(unit))roster.Add(unit);
   if(active&&!party.Contains(unit))party.Add(unit);
  }
  static void Sync(){
   var player=Game.HasInstance?Game.Instance.Player:null;
   var main=player?.MainCharacterEntity;
   if(main==null||string.IsNullOrEmpty(player.GameId)){roster.Clear();party.Clear();if(live.Count>0)Clear();return;}
   if(campaign!=player.GameId){openPicker=null;Clear();campaign=player.GameId;selected=null;notices.Clear();retry.Clear();}
   party.Clear();roster.Clear();
   Add(main,true);
   var activeParty=player.Party;
   foreach(var u in activeParty)Add(u,true);
   foreach(var u in player.ActiveCompanions)Add(u,false);
   foreach(var u in player.RemoteCompanions)Add(u,false);
   present.Clear();
   bool migrated=false;
   foreach(var u in roster){
    var id=u.UniqueId;var view=u.View;var m=view?view.AnimationManager:null;
    if(!m||m.IsInDollRoom){notices[id]="Will apply when this character is loaded.";continue;}
    present.Add(m);
    var p=enabled?settings.Find(campaign,id,u==main,false):null;
    bool female=(int)u.Gender!=0;
    if(p!=null)migrated|=p.MigrateChoices(female);
    int code=p==null?0:p.Code();
    Live old;live.TryGetValue(m,out old);
    var source=m.AnimationSet;
    if((old==null&&code==0)||(old!=null&&old.code==code&&old.campaign==campaign&&old.id==id&&old.source==source)){
     // Refresh the cached micro-idle and stance once when crossing the fallback boundary.
     if(old!=null && old.cachedCombat!=ActiveCombat(old,m) && !m.IsInExclusiveState &&
        (view.MovementAgent==null||!view.MovementAgent.IsReallyMoving))
      Refresh(m,old,old);
     notices.Remove(id);continue;
    }
    if(!source || m.IsInExclusiveState || (view.MovementAgent!=null&&view.MovementAgent.IsReallyMoving)){
     notices[id]="Waiting for the character to stop.";continue;
    }
    if(code==0){Remove(m);notices.Remove(id);continue;}
    float until;if(retry.TryGetValue(id,out until)&&Time.realtimeSinceStartup<until)continue;
    try{
     var current=Build(p,source,female);
     live[m]=current;
     try{Refresh(m,old,current);}catch{Remove(m);throw;}
     notices.Remove(id);retry.Remove(id);
     entry.Logger.Log("Applied animation choices for "+u.CharacterName+" ("+source.name+").");
    }catch(Exception ex){
     Remove(m);notices[id]="Could not apply. "+ex.GetBaseException().Message;
     retry[id]=Time.realtimeSinceStartup+15;Error(ex);
    }
   }
   foreach(var m in live.Keys.ToArray())if(!m||!present.Contains(m))Remove(m);
   if(migrated)settings.Save(entry);
  }
  static int filter;
  static string openPicker;
  static readonly string[] filters={"Party","All companions"};
  const float CategoryWidth=155f;
  const float ButtonWidth=76f;
  static readonly (Style Value,string Label)[] styleOptions={
   (Style.Aeldari,"Aeldari"),
   (Style.Argenta,"Argenta"),
   (Style.BladeDancerFemale,"Blade Dancer (female)"),
   (Style.BladeDancerMale,"Blade Dancer (male)"),
   (Style.Cassia,"Cassia"),
   (Style.Corrupted,"Corrupted Human"),
   (Style.Harlequin,"Harlequin"),
   (Style.Basic,"Human"),
   (Style.HumanFemale,"Human (female)"),
   (Style.HumanMale,"Human (male)"),
   (Style.Mutant,"Mutant Human"),
   (Style.MutantFemale,"Mutant Human (female)"),
   (Style.MutantMale,"Mutant Human (male)"),
   (Style.Pasqal,"Pasqal"),
   (Style.SpaceMarine,"Space Marine"),
   (Style.Stella,"Stella")
  };
  static readonly (bool Value,string Label)[] fixedSpeedOptions={(true,"Fixed (7 m/s)")};

  static int Choices(params Style[] styles){
   int mask=0;
   foreach(var style in styles)mask|=1<<(int)style;
   return mask;
  }
  static readonly int walkChoices=Choices(Style.Basic,Style.Cassia,Style.Aeldari,Style.Argenta,
   Style.Pasqal,Style.Corrupted,Style.SpaceMarine);
  static readonly int runChoices=walkChoices|Choices(Style.Mutant);
  static readonly int standingChoices=(walkChoices&~Choices(Style.Basic))|
   Choices(Style.HumanMale,Style.HumanFemale,Style.MutantMale,Style.MutantFemale);
  static readonly int timedChoices=Choices(Style.Basic,Style.Cassia,Style.BladeDancerFemale,Style.Aeldari,
   Style.Argenta,Style.Stella,Style.MutantMale,Style.MutantFemale,Style.SpaceMarine);
  static readonly int combatChoices=Choices(Style.HumanMale,Style.HumanFemale,Style.BladeDancerMale,Style.BladeDancerFemale,Style.Aeldari,
   Style.Pasqal,Style.SpaceMarine,Style.Harlequin);

  static Style StyleRow(string title,Style value,int mask){
   return OverrideRow(title,value,Style.Default,
    styleOptions.Where(option=>(mask&(1<<(int)option.Value))!=0));
  }
  static T OverrideRow<T>(string title,T value,T defaultValue,IEnumerable<(T Value,string Label)> options){
   var comparer=EqualityComparer<T>.Default;
   bool hasOverride=!comparer.Equals(value,defaultValue);
   GUILayout.BeginHorizontal();
   GUILayout.Label(title,GUILayout.Width(CategoryWidth));
   if(hasOverride){
    string label=options.FirstOrDefault(option=>comparer.Equals(option.Value,value)).Label;
    GUILayout.Label(label??value.ToString(),GUILayout.ExpandWidth(false));
    if(GUILayout.Button("Remove",GUILayout.Width(ButtonWidth))){
     value=defaultValue;
     openPicker=null;
    }
   }else if(GUILayout.Button(openPicker==title?"Cancel":"Add",GUILayout.Width(ButtonWidth))){
    openPicker=openPicker==title?null:title;
   }
   GUILayout.EndHorizontal();

   if(!hasOverride && openPicker==title){
    foreach(var option in options){
     GUILayout.BeginHorizontal();
     GUILayout.Space(CategoryWidth);
     GUILayout.Label(option.Label,GUILayout.Width(190));
     bool add=GUILayout.Button("Add",GUILayout.Width(ButtonWidth));
     GUILayout.EndHorizontal();
     if(add){
      value=option.Value;
      openPicker=null;
     }
    }
   }
   return value;
  }

  static void Draw(UnityModManager.ModEntry mod){
   if(roster.Count==0){GUILayout.Label("Load a game to choose a character.");return;}
   int nextFilter=GUILayout.SelectionGrid(filter,filters,2,GUILayout.Width(340));
   if(nextFilter!=filter)openPicker=null;
   filter=nextFilter;
   var list=filter==0?party:roster;
   if(list.Count==0)return;
   int index=Math.Max(0,list.FindIndex(x=>x.UniqueId==selected));
   string[] names=list.Select(x=>x.CharacterName).ToArray();
   int pick=GUILayout.SelectionGrid(index,names,Math.Min(5,names.Length));
   if(pick<0||pick>=list.Count)return;
   var unit=list[pick];
   if(selected!=unit.UniqueId)openPicker=null;
   selected=unit.UniqueId;
   var p=settings.Find(campaign,selected,unit==roster[0],true);
   bool migrated=p.MigrateChoices((int)unit.Gender!=0);
   int before=p.Code();
   GUILayout.Space(10);
   string notice;if(notices.TryGetValue(selected,out notice))GUILayout.Label(notice);
   p.Walk=StyleRow("Walk",p.Walk,walkChoices);
   p.Run=StyleRow("Run",p.Run,runChoices);
   p.StandardRunSpeed=OverrideRow("Run speed",p.StandardRunSpeed,false,fixedSpeedOptions);
   p.Standing=StyleRow("Standing idle",p.Standing,standingChoices);
   p.Timed=StyleRow("Timed Idles",p.Timed,timedChoices);
   p.Combat=StyleRow("Combat",p.Combat,combatChoices);
   if(migrated||before!=p.Code()){settings.Save(mod);retry.Remove(selected);next=0;}
  }
 } }
