// Editor only: a disposable map-free scene avoids changing the user's saved scene.
if(Editor.SceneEditorSession.Active.Scene.Name=="PAYDAY particle network test")
	throw new Exception("Test scene already exists.");
var session=Editor.SceneEditorSession.CreateDefault();
session.Scene.Name="PAYDAY particle network test";
session.MakeActive();
using(var scope=session.Scene.Push())
{
	var floor=new GameObject(true,"Particle test floor");
	floor.WorldPosition=Vector3.Down*3.2f;
	floor.WorldScale=new Vector3(20,20,.1f);
	floor.AddComponent<ModelRenderer>().Model=Model.Cube;
	floor.AddComponent<BoxCollider>();
}
return new{Scene=session.Scene.Name};
