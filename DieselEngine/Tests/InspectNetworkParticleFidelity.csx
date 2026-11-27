if(!Networking.IsActive)throw new Exception("Requires active network connection.");
var scene=Game.ActiveScene??throw new Exception("No live scene.");
var deadline=DateTime.UtcNow.AddSeconds(60);
int lights=0,models=0,trails=0,collisions=0,children=0,roots=0;
while(DateTime.UtcNow<deadline)
{
	var effects=scene.GetAllObjects(true).Where(g=>g.Name.StartsWith("PAYDAY fidelity "))
		.SelectMany(g=>g.Components.GetAll()).Where(c=>c.GetType().Name=="PaydayEffect").ToArray();
	roots=Math.Max(roots,effects.Length);
	int Sum(string key)=>effects.Sum(e=>(int)e.GetType().GetProperty(key).GetValue(e));
	lights=Math.Max(lights,Sum("LightCount"));models=Math.Max(models,Sum("ModelCount"));
	trails=Math.Max(trails,Sum("TrailCount"));collisions=Math.Max(collisions,Sum("CollisionCount"));
	children=Math.Max(children,Sum("ChildSpawnCount"));
	if(roots==4 && lights>0 && models>0 && trails>0 && collisions>0 && children>0)
		return new{Networking.IsHost,roots,lights,models,trails,collisions,children,Result="PASS: replicated effect roots, local visuals and collision children"};
	await Task.Delay(20,cancellationToken);
}
throw new Exception($"Network fidelity incomplete: roots={roots}, lights={lights}, models={models}, trails={trails}, collisions={collisions}, children={children}");
