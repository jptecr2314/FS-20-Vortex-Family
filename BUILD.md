# Building FS-20 Vortex Family 0.8.2.9

Use Windows, PowerShell 7, .NET Framework 4.8, a licensed Nuclear Option 0.35.4 installation and BepInEx 5.4.23.6. Install Blueprinter 2.2.0 or later for gameplay. The game and loader assemblies are supplied by your own installation.

Extract the full source archive. In PowerShell, set the NUCLEAR_OPTION_PATH environment variable to the game directory, then run the following from the extracted folder.

~~~powershell
./build.ps1 -GamePath $env:NUCLEAR_OPTION_PATH
~~~

The build restores Microsoft.Net.Compilers.Toolset 4.8.0 and verifies its package hash. To use an existing copy, pass -Compiler with the path to the net472 csc.exe in that toolset.

The script generates BuddyFinish.bin, compiles the family using build-spec.json and calls Pathfinder/build.ps1 to build SR-116 Pathfinder 0.5.4. Both Pathfinder C# files are part of the plugin. The prepared content bundle keeps its original filename. The output is under build/BepInEx/plugins/VortexConventional. The build does not install files into the game.

The release checksum applies to the distributed ZIP. Local compiler inputs and paths can affect build hashes. See LICENSE and the third-party notices in both folders.
