# Build on Windows 11 x64

Install .NET SDK 11.0.101 or a compatible patch in its feature band, including Windows Desktop targeting packs. Visual Studio is optional. Run from the repository root in PowerShell.

```powershell
dotnet --list-sdks
dotnet restore Luna.sln
dotnet build Luna.sln -c Release --no-restore
dotnet run --project tests/Luna.Tests -c Release --no-build
dotnet run --project src/Luna.App -c Release --no-build -- --simulator
```

No third-party PackageReference. On the verified machine an offline restore works with
`dotnet restore Luna.sln --source "$env:USERPROFILE\.nuget\packages"`.
For machines where the build server cannot start, use `--disable-build-servers -m:1` with build.
See [packaging](PACKAGING.md) for runtime packs. Build tools may need network access initially. The installed application does not.

The solution contains four product projects and three executable test harnesses. A failed check exits nonzero. Use the explicit commands in [testing](TESTING.md), as dotnet test alone will not run these executables.
