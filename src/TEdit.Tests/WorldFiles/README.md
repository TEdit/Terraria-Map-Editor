# Test world fixtures

Terraria `.wld` fixtures are stored as immutable, single-file `.wld.zip` archives in Git LFS.
Tests extract missing worlds into their output directory during module initialization.

Add a fixture from the repository root with:

```powershell
./tools/Add-TestWorld.ps1 C:\path\to\new-version.wld
```

Use the optional second argument to place or rename a fixture:

```powershell
./tools/Add-TestWorld.ps1 C:\path\to\world.wld calamity/Calamity1.wld
```

Archives are immutable. Add a new archive instead of replacing an existing fixture.
Uncompressed `.wld` files under this directory are ignored by Git.

## CI runs two worlds

By default the tests use every fixture. CI sets `TEDIT_TEST_WORLDS=ci`, which keeps only the
newest version world (the highest `vX.Y.Z.W.wld.zip`) and `CalamitySmall`, so CI downloads about
2 MB from Git LFS. Tests that name any other fixture are skipped. To try the CI set locally:

```powershell
$env:TEDIT_TEST_WORLDS = 'ci'; dotnet test --project src/TEdit.Tests; Remove-Item Env:TEDIT_TEST_WORLDS
```

A newly added version world becomes the CI world automatically. Add it to the explicit
`[Arguments]` lists in `Terraria/WorldTests.cs` that name the previous newest world, and record its
hashes in `Terraria/WorldSaveFingerprints.txt` (the failing byte test prints them).
