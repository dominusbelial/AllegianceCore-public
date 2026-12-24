Crystal pack for a server in Docker (optional)
==============================================

Install:
1. Copy every file of the crystal pack into this folder, so that pack.json lies here.
   Or set ALLEGIANCE_CRYSTAL_PACK_PATH to the pack's folder.
2. Set "staticCore": "PCrys001.igc" in the server's JSON file.
3. Restart the server. Its log says "the PCrys001 pack found".

Uninstall: set staticCore back to "PCore001.igc", remove the files again (not this one), restart.

Every player needs the same pack. Without it they are told so before they join.
Git ignores everything here except this file: the pack holds original game data.
