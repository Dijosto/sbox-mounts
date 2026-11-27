var scene=Game.ActiveScene??throw new Exception("No live scene.");
if(Networking.IsHost)
{
	var roots=scene.GetAllObjects(true).Where(g=>g.Name.StartsWith("PAYDAY fidelity ")).ToArray();
	foreach(var root in roots)root.Destroy();
	return new{Removed=roots.Length};
}
var deadline=DateTime.UtcNow.AddSeconds(20);
while(DateTime.UtcNow<deadline)
{
	if(!scene.GetAllObjects(true).Any(g=>g.Name.StartsWith("PAYDAY fidelity ") || g.Name=="PAYDAY child effect" || g.Name.StartsWith("PAYDAY particle ")))
		return new{Result="PASS: remote root, child and extra-visual cleanup"};
	await Task.Delay(50,cancellationToken);
}
throw new Exception("Remote fidelity effects leaked after host cleanup.");
