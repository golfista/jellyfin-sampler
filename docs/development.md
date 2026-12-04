# Development

## Build

Needs the .NET 10 SDK. Jellyfin's own assemblies and SQLite come from the server at run time, so the plugin folder only needs the DLL.

```sh
./build.sh   # dotnet publish -c Release -o dist
```

Install by hand: copy `dist/Jellyfin.Plugin.CantvComments.dll` into `<Jellyfin config>/plugins/Sampler_<version>/` and restart Jellyfin. Jellyfin writes the folder's `meta.json` itself.

Check the log after the restart:

```
Loaded assembly Jellyfin.Plugin.CantvComments, Version=0.5.N …
[cantv-comments] index.html transform registered            (needs File Transformation)
[cantv-comments] settings page registered with Plugin Pages (needs Plugin Pages)
```

## Versions

- `AssemblyVersion` and `FileVersion` in the `.csproj` change on **every** DLL change. The plugin catalog and update checks compare them.
- Releases are tagged `v<version>` and carry `sampler_<version>.zip` (the DLL). `manifest.json` in this repo lists every release for Jellyfin's plugin catalog.

## Web-only changes

Files in `{DataPath}/cantv-comments/web/` (`widget.js`, `widget.css`, `settings.html`) win over the DLL's embedded copies, so web changes can be tried without a restart. The script tags carry the file's modification time, so browsers pick up a new copy at once. Delete the folder to go back to the DLL's copies.

## Conventions

- `widget.js` and `widget.css` use **LF** line endings.
- Check JS syntax before shipping:
  `node -e "new Function(require('fs').readFileSync('src/Jellyfin.Plugin.CantvComments/Web/widget.js','utf8'))"`.
- Any child URL (playlist, subtitle) stays versioned with `?v=<mtime>`, because browsers and reverse proxies cache `/web/trailers/` aggressively.
- Behind a reverse proxy, every `/cantv/<area>/` route has to reach Jellyfin.
- Internal ids never change: assembly `Jellyfin.Plugin.CantvComments`, GUID `dcaa8ebf-ca83-4054-8d81-fda9a3e90a04`, routes `/cantv/*`, data folder `cantv-comments/`.
- New query flags are taken as strings (`1`, `true`, `yes`, `on`): ASP.NET answers 400 to `=1` on a `bool?` parameter.

## Rules the code keeps

- Never call Jellyfin `DELETE /Items/{id}`: it deletes the media file from disk.
- Keys for third parties are always read from files named in the settings, never stored in the config.
- Previews are never transcoded: only pre-made browser copies play.
- Outside services stay off until an admin sets them up; nothing that identifies a person is sent to them.
