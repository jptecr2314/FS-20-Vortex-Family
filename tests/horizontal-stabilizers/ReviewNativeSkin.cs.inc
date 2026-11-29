 private static void HSTick(Component controller){Set(controller,"nextPoll",-1f);controller.GetType().GetMethod("LateUpdate",Flags).Invoke(controller,null);}
 private static void ReviewHSNativePart(Component marker,Action<bool,string> check){
  var part=marker.GetComponent(Utilities.game_type("AeroPart"));var c=marker.GetComponent(P("Fs20HSNativeDamageVisual"));
  check(c!=null,"HS uses native skin presentation "+marker.name);
  check(marker.GetComponent(P("Fs20TDamageState"))==null,"HS has no authored health-stage mesh switch "+marker.name);
  var skins=(Renderer[])Member(c,"skins");var geometry=(GameObject[])Member(c,"geometry");
  check(skins.Length==3,"Three native skin LODs "+marker.name);
  var meshes=skins.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).ToArray();
  var colliders=marker.GetComponentsInChildren<MeshCollider>(true);check(colliders.Length==1,"One native hull, no damage-state collider alternatives "+marker.name);
  var hull=colliders[0].sharedMesh;float area=(float)Member(part,"wingArea"),mass=(float)Member(part,"mass");
  var effects=Member(part,"damageEffects");effects.GetType().GetMethod("Clear").Invoke(effects,null);
  Set(part,"disintegrationEffects",Array.Empty<GameObject>());
  Set(part,"hitPoints",100f);Set(part,"fragmented",false);
  foreach(float hp in new[]{100f,80f,60f,40f,20f,0f}){
   float loss=(float)Member(part,"hitPoints")-hp;
   part.GetType().GetMethod("ApplyDamage",Flags).Invoke(part,new object[]{0f,0f,0f,loss});HSTick(c);
   check((float)Member(part,"hitPoints")==hp,"Native ApplyDamage owns health "+marker.name+" "+hp);
   check(geometry.All(g=>g.activeSelf),"Native masked skin retains its attached geometry "+marker.name+" "+hp);
   check(skins.Select(r=>r.GetComponent<MeshFilter>().sharedMesh).SequenceEqual(meshes),"Health does not rebuild or replace skin meshes "+marker.name+" "+hp);
   check(colliders[0].sharedMesh==hull&&(float)Member(part,"wingArea")==area&&(float)Member(part,"mass")==mass,"Shader holes do not invent collision, area or mass loss "+marker.name+" "+hp);
  }
  part.GetType().GetMethod("Repair",Flags).Invoke(part,null);HSTick(c);check((float)Member(part,"hitPoints")==100f,"Native repair restores owner health "+marker.name);
  Set(part,"fragmented",true);HSTick(c);check(geometry.All(g=>!g.activeSelf),"Native fragmentation hides skins and internals "+marker.name);
  Set(part,"fragmented",false);HSTick(c);
 }
 private static void ReviewHSNativeRoots(GameObject clone,Action<bool,string> check){
  var all=clone.GetComponentsInChildren(P("Fs20HSNativeDamageVisual"),true);check(all.Length==4,"Native skin controller belongs to exactly four existing HS owners");
  foreach(Component c in all){HSTick(c);var legacy=(Renderer[])Member(c,"legacy");check(legacy.All(r=>r==null||r.forceRenderingOff),"Legacy shell remains suppressed after native cloning "+c.name);}
 }
 private static void ReviewHSNativeDetach(GameObject clone,Action<bool,string> check){
  var unitType=Utilities.game_type("UnitPart");var aeroType=Utilities.game_type("AeroPart");var cameraType=Utilities.game_type("CameraStateManager");
  System.Reflection.FieldInfo singleton=null;for(Type t=cameraType;t!=null&&singleton==null;t=t.BaseType)singleton=t.GetField("i",Flags|System.Reflection.BindingFlags.DeclaredOnly);
  if(singleton==null)throw new Exception("Camera singleton contract missing");
  var saved=singleton.GetValue(null);var cameraObject=new GameObject("Private native HS detach camera");cameraObject.SetActive(false);var camera=cameraObject.AddComponent(cameraType);singleton.SetValue(null,camera);
  var support=new GameObject("Private native HS support");var supportBody=support.AddComponent<Rigidbody>();supportBody.isKinematic=true;
  try{foreach(Component marker in clone.GetComponentsInChildren(P("Fs20CHSStabilator"),true)){
   var part=marker.GetComponent(aeroType);var parent=marker.transform.parent.GetComponent(unitType);marker.gameObject.SetActive(false);
   Set(part,"xform",part.transform);Set(parent,"xform",parent.transform);Set(parent,"rb",supportBody);unitType.GetMethod("CreateAttachInfo",Flags).Invoke(part,new object[]{parent});
   if(!(bool)Member(part,"simplePhysics")){var body=marker.gameObject.AddComponent<Rigidbody>();body.useGravity=false;Set(part,"rb",body);}else Set(part,"rb",supportBody);
   var proxy=marker.GetComponentInChildren(P("Fs20TDamageProxy"),true);proxy.GetType().GetMethod("ApplyDamage").Invoke(proxy,new object[]{0f,0f,0f,45f});
   var c=marker.GetComponent(P("Fs20HSNativeDamageVisual"));HSTick(c);check((float)Member(part,"hitPoints")==55f,"Damage proxy forwards to the native owner "+marker.name);
   var source=marker.GetComponentInChildren<MeshCollider>(true);var probe=new GameObject("Private native convex hull probe");
   try{probe.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);probe.transform.localScale=source.transform.lossyScale;
    var collider=probe.AddComponent<MeshCollider>();collider.convex=true;collider.sharedMesh=source.sharedMesh;Physics.SyncTransforms();
    var v=collider.sharedMesh.vertices;var middle=collider.transform.TransformPoint(v.Aggregate(Vector3.zero,(a,b)=>a+b)/v.Length);
    check(collider.Raycast(new Ray(middle+Vector3.up*2,Vector3.down),out _,4),"Native hull cooks and remains queryable after skin damage "+marker.name);
   }finally{Object.DestroyImmediate(probe);}
   bool near=marker.name.EndsWith("R");camera.transform.position=part.transform.position+Vector3.up*(near?10:20000);
   aeroType.GetMethod("Detach",Flags).Invoke(part,new object[]{Vector3.forward*50,Vector3.zero});HSTick(c);
   check((bool)unitType.GetMethod("IsDetached",Flags).Invoke(part,null),"Actual native Detach marks the HS owner detached "+marker.name);
   check((float)Member(part,"wingEffectiveness")==0,"Native detach removes aerodynamic effectiveness "+marker.name);
   var geometry=(GameObject[])Member(c,"geometry");
   check(near?geometry.All(g=>!g.activeSelf):geometry.All(g=>g.activeSelf),near?"Near native fragmentation hides complete HS geometry":"Far native debris retains skin and internal structure");
   Object.DestroyImmediate(marker.gameObject);
  }}finally{singleton.SetValue(null,saved);Object.DestroyImmediate(cameraObject);Object.DestroyImmediate(support);}
 }
