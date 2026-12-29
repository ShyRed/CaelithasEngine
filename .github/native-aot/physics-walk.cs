// The nightly's check that Physics works as NativeAOT: a Character walks over a floor and is stopped by a trunk. NativeAOT binds
// a native library by other code than CoreCLR, and drops without a word what a binding finds by reflection, so no test under
// `dotnet test` can fail on it. Only the nightly builds this file: a change to the types it uses can break it there and not in a
// pull request.
#:project ../../src/CaelithasEngine.Physics/CaelithasEngine.Physics.csproj
#:property RestorePackagesWithLockFile=false
#:property PublishAot=true
#:property AssemblyName=physics-walk

using System.Numerics;
using Brutal.Numerics;
using CaelithasEngine.Physics;
using CaelithasEngine.Universe;

using var scene = new PhysicsScene(default, Gravity.Uniform(new double3(0, -9.81, 0)));
var floor = new BoxCollider(new Vector3(0, -1, 0), Quaternion.Identity, new Vector3(50, 1, 50));
var trunk = new CapsuleCollider(default, new Vector3(0, 6, 0), 0.4f);
scene.AddStatic(new PhysicsDescription(0, default, boxes: [floor]), default);
scene.AddStatic(new PhysicsDescription(0, default, capsules: [trunk]), new UniversePosition(default, new double3(2, 0, 0)), layers: Layers.Custom(0));
scene.AddStatic(new PhysicsDescription(0, default, capsules: [trunk]), new UniversePosition(default, new double3(5, 0, 0)));
var walker = scene.AddCharacter(default);
walker.Input = new CharacterInput { Move = new double3(1, 0, 0) };
for (var i = 0; i < 600; i++)
{
    scene.Step();
}

// Through the first trunk, whose layer it doesn't ask for, and up to the second.
var x = walker.Position.Offset.X;
Console.WriteLine($"Walked {x:F2} m, on {walker.Footing}.");
return x is > 4 and < 5 && walker.Footing == Footing.Ground ? 0 : 1;
