using System;using System.IO;using System.Reflection;using System.Reflection.Emit;using System.Linq;using System.Collections.Generic;using HarmonyLib;
using Human=Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionLocoMotionHuman;
using WeaponStyle=Kingmaker.View.Animation.WeaponAnimationStyle;
using Speed=Code.Visual.Animation.WalkSpeedType;
class Test{
 static int Main(string[] args){
 AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{var n=new AssemblyName(e.Name).Name+".dll";var f=args.Select(x=>Path.Combine(x,n)).FirstOrDefault(File.Exists);return f==null?null:Assembly.Load(File.ReadAllBytes(f));};
 try{Run();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
 static void Run(){
 var t=typeof(CassiaWalkDirect.Main);
 var ser=new System.Xml.Serialization.XmlSerializer(typeof(CassiaWalkDirect.Settings));
 var s=(CassiaWalkDirect.Settings)ser.Deserialize(new StringReader("<Settings><UseCassiaWalk>true</UseCassiaWalk><UseCassiaRun>true</UseCassiaRun><UseCassiaIdle>true</UseCassiaIdle><UseCassiaVariants>true</UseCassiaVariants></Settings>"));
 var hero=s.Find("campaign","hero",true,false);
 if(hero==null||hero.Code()!=1170)throw new Exception("old preferences");
 if(s.Find("campaign","other",false,false)!=null)throw new Exception("leak");
 var other=s.Find("campaign","other",false,true);other.Standing=CassiaWalkDirect.Style.Argenta;other.StandardRunSpeed=true;other.Combat=CassiaWalkDirect.Style.BladeDancer;
 var separate=s.Find("other campaign","other",false,true);
 if(separate.Code()!=0)throw new Exception("campaign leak");
 hero.Walk=hero.Run=hero.Standing=hero.Timed=CassiaWalkDirect.Style.Default;
 var stream=new MemoryStream();ser.Serialize(stream,s);stream.Position=0;
 var x=(CassiaWalkDirect.Settings)ser.Deserialize(stream);
 if(x.Find("campaign","hero",true,false).Code()!=0||x.Find("campaign","other",false,false).Code()!=45376)throw new Exception("roundtrip");
 var codes=new HashSet<int>();
 for(int w=0;w<6;w++)for(int r=0;r<6;r++)for(int i=0;i<6;i++)for(int v=0;v<5;v++)foreach(int c in new[]{0,1,3,4}){
  var p=new CassiaWalkDirect.Profile{Walk=(CassiaWalkDirect.Style)w,Run=(CassiaWalkDirect.Style)r,Standing=(CassiaWalkDirect.Style)i,Timed=(CassiaWalkDirect.Style)v,Combat=(CassiaWalkDirect.Style)c};
  if(!codes.Add(p.Code()))throw new Exception("collision");
  p.StandardRunSpeed=true;
  if(!codes.Add(p.Code()))throw new Exception("speed collision");
 }
 Console.WriteLine("Legacy migration, per-character isolation, campaign isolation, explicit Default persistence and "+codes.Count+" distinct profile combinations passed.");
 var h=new Harmony("offline.check");
 var movement=AccessTools.DeclaredMethod(typeof(Human),"GetMovementSpeed");
 h.Patch(movement,transpiler:new HarmonyMethod(t,"InjectSpeed"));
 if(PatchProcessor.GetCurrentInstructions(movement).Count(i=>i.Calls(AccessTools.Method(t,"RunSpeed")))!=1)throw new Exception("speed hook");
 var choose=(Func<float,Speed,bool,bool,float>)Delegate.CreateDelegate(typeof(Func<float,Speed,bool,bool,float>),AccessTools.Method(t,"SelectSpeed"));
 int checks=0;
 foreach(Speed gait in Enum.GetValues(typeof(Speed)))
 foreach(bool combat in new[]{false,true})foreach(bool standard in new[]{false,true})
 foreach(float speed in new[]{1.2f,6f,7f,9f}){
  float expected=standard&&!combat&&gait==Speed.Run?7f:speed;
  if(choose(speed,gait,combat,standard)!=expected)throw new Exception("speed selection");
  checks++;
 }
 Console.WriteLine(checks+" speed cases passed.");
 AccessTools.Method(t,"PatchZealot").Invoke(null,new object[]{h});
 var attack=typeof(Kingmaker.Visual.Animation.Kingmaker.Actions.WarhammerUnitAnimationActionHandAttack);
 foreach(string name in new[]{"GetReadyVariant","GetAttackVariant","GetUnreadyVariant","GetVariantsCount","OnStart"}){
  var instructions=PatchProcessor.GetCurrentInstructions(AccessTools.DeclaredMethod(attack,name));
  if(instructions.Count(i=>i.Calls(AccessTools.Method(t,"AttackSettings")))!=1)throw new Exception("Attack hook "+name);
 }
 var fallback=AccessTools.Method(t,"NeedsHumanAttack");
 int cases=0;
 foreach(CassiaWalkDirect.Style style in Enum.GetValues(typeof(CassiaWalkDirect.Style)))
 foreach(Kingmaker.View.Animation.AnimationAlternativeStyle attackVariant in Enum.GetValues(typeof(Kingmaker.View.Animation.AnimationAlternativeStyle))){
  bool expected=(style==CassiaWalkDirect.Style.Aeldari||style==CassiaWalkDirect.Style.BladeDancer)&&new[]{4,5,7,8}.Contains((int)attackVariant);
  if((bool)fallback.Invoke(null,new object[]{style,attackVariant})!=expected)throw new Exception("Unexpected fallback "+style+" "+attackVariant);
  cases++;
 }
 Console.WriteLine(cases+" combat style and attack variant checks passed. All five attack hooks verified.");
 var fallbackForHands=AccessTools.Method(t,"NeedsBasicCombat");
 int combinations=0;
 foreach(CassiaWalkDirect.Style choice in Enum.GetValues(typeof(CassiaWalkDirect.Style)))
 foreach(WeaponStyle main in Enum.GetValues(typeof(WeaponStyle)))
 foreach(WeaponStyle off in Enum.GetValues(typeof(WeaponStyle))){
  bool expected=choice==CassiaWalkDirect.Style.Aeldari &&
   ((int)main==24||(int)main==25||(int)off==24||(int)off==25);
  if((bool)fallbackForHands.Invoke(null,new object[]{choice,main,off})!=expected)
   throw new Exception("Unexpected combat fallback "+choice+" "+main+" "+off);
  combinations++;
 }
 Console.WriteLine(combinations+" combat and hand style combinations passed.");
 var manager=typeof(Kingmaker.Visual.Animation.Kingmaker.UnitAnimationManager);
 var kind=typeof(Kingmaker.Visual.Animation.Kingmaker.UnitAnimationType);
 h.Patch(AccessTools.DeclaredMethod(manager,"GetAction",new[]{kind}),postfix:new HarmonyMethod(t,"ActionFor"));
 var variant=AccessTools.DeclaredMethod(typeof(Kingmaker.Visual.Animation.Kingmaker.Actions.UnitAnimationActionVariantIdle),"OnStart");
 h.Patch(variant,transpiler:new HarmonyMethod(t,"InjectVariants"));
 var code=PatchProcessor.GetCurrentInstructions(variant);
 int pos=code.FindIndex(i=>i.Calls(AccessTools.Method(t,"Variants")));
 if(pos<1||code[pos-2].labels.Count==0)throw new Exception("branch target");
 foreach(string name in new[]{"OnUpdate","SelectClip","UpdateCurrentClips"}){
  var m=AccessTools.DeclaredMethod(typeof(Human),name);
  h.Patch(m,transpiler:new HarmonyMethod(t,"InjectCombat"));
  if(name!="UpdateCurrentClips")h.Patch(m,transpiler:new HarmonyMethod(t,"Inject"),postfix:name=="SelectClip"?new HarmonyMethod(t,"ApplyStanding"):null);
  var patched=PatchProcessor.GetCurrentInstructions(m);
  Console.WriteLine(name+" combat redirects "+patched.Count(i=>i.Calls(AccessTools.Method(t,"CombatSource")))+", gait redirects "+patched.Count(i=>i.Calls(AccessTools.Method(t,"Choose"))));
 }
 Console.WriteLine("All Harmony hooks installed in offline process.");
 }}
