# The tecton command

Same projects, same operations as the desktop app (T6). Run `tecton help` or `tecton <command> --help`.

```bash
dotnet run --project src/Tecton.Cli -- help
```

## For agents
- Every command takes `--json` and then prints **exactly one JSON object** on stdout, errors included:
  `{"ok": false, "error": {"kind": "...", "exit_code": 5, "message": "..."}}`.
- Nodes are named by id (`b_3f9a01c2`) or by a name only one node has. Scripts should keep the ids that `add` prints.
- A change that fails saves nothing. Unknown options are errors, not ignored.
- `tecton properties --json` lists every settable key with its type; `tecton styles --json` lists the styles.

## Exit codes
| code | meaning |
|---|---|
| 0 | ok |
| 1 | the command ran and what it checked has errors (validate, generate, export) |
| 2 | wrong command line |
| 3 | file or node not found |
| 4 | the project file can't be read (not JSON, unknown key, newer format) |
| 5 | the change was refused (locked node, bad value, file exists…); nothing saved |
| 10 | a bug in Tecton |

## Commands
| command | does |
|---|---|
| `new <file> [--name] [--force]` | create an empty project |
| `info <file>` | the node tree |
| `project <file> [key=value …]` | show or set `name`, `projection`, `origin=x,z`, `latitude`, `longitude`, `attribution=a\|b` |
| `add site\|group <file> [--name] [--parent] [--at x,z\|x,y,z] [--rotation]` | add a container; prints its id |
| `add building <file> (--footprint "x,z x,z …" \| --rect WxD) [--name] [--parent] [--at] [--rotation] [--<property> value …]` | add a building, e.g. `--levels 5 --style kamienica --start-year 1905` |
| `add reference <file> --image <picture> --width <m> [--opacity 0..1] [--at] [--rotation]` | a picture on the ground to trace over (not exported) |
| `duplicate <file> <node> … [--offset x,z] [--variants]` | copies beside the originals with new ids; `--variants` also gives buildings new seeds |
| `set <file> <node> key=value …` | change properties in one step; `key=` unsets (the generator decides again) |
| `get <file> <node>` | a node's properties |
| `remove <file> <node>` | remove a node and everything under it |
| `move <file> <node> (--to <parent> \| --top)` | re-parent a node |
| `validate <file> [--generate]` | check the model; `--generate` also runs BadBuilding's own checks |
| `generate <file> [<node>]` | generate and report style, storeys, height, roof, triangles, issues; writes nothing |
| `export <file> --out <dir> [--node <node>]` | write GLB + LODs + Noor manifests per building and the placement manifest |
| `osm import <file> (--osm <data.osm> \| --around <lat,lon> [--radius 150] \| --bbox <minlon,minlat,maxlon,maxlat>) [--name] [--projection "<PROJ>" \| --baltic-drive] [--no-streets] [--terrain] [--server osm\|overpass\|<url>]` | import real buildings (and streets, and with `--terrain` the ground's heights) from OpenStreetMap into a new site |
| `terrain <file> [--spacing 20] [--margin 30] [--server <url>] [--datasets eudem25m,srtm30m]` | download ground heights under the project's buildings; they then stand on the slope |
| `osm refresh <file> (--osm <data.osm> \| --download) [--add-new]` | update OSM buildings from newer data; edits are kept, conflicts reported |
| `geo <file> (--latlon <lat,lon> \| --xz <x,z>)` | convert between latitude/longitude and project coordinates |
| `render <file> --out <png> [--width] [--height] [--top] [--yaw] [--pitch] [--node] [--cut <storey>]` | a picture of the project (or one node), no GPU needed; `--top` is a plan facing north; `--cut` slices buildings with interiors to show a storey |
| `interior <file> <node> [--storey <n>]` | generate the building's interior (`set … interior=generated` first) and list its rooms storey by storey (`--json` has the room and furniture ids) |
| `plan <file> <node> room <id> [--kind <kind>] [--name <text>]` | change a room's kind (it is furnished again for it) or name it; ids can be shortened to a unique ending (`living0`) |
| `plan <file> <node> furniture <id> [--move dx,dz] [--turn <n>] [--remove \| --restore]` | move (project metres), turn (quarter turns) or remove a piece |
| `plan <file> <node> add <library/item> --at x,z [--storey <n>] [--angle <deg>] [--free]` | add a piece from the catalogue, its middle at a project position (the library can be left out for built-in pieces: `piano`); a piece that stands against walls goes against the nearest wall of its room (clear of doorways) unless `--angle` or `--free`; others are squared up with the rooms. `furniture added/a1 --against-wall` puts one there later. It is then `added/a1`…: `plan … furniture added/a1 --move/--turn/--remove` |
| `plan <file> <node> reset [room <id> \| furniture <id>]` | back to the generated plan, all of it or one room or piece (`reset` alone also removes added pieces) |
| `plan <file> <node> wall <room> <room> --by <m>` | move the wall between two rooms (the whole straight wall, a flight against it too) by metres into the second room (negative: into the first) |
| `plan <file> <node> split <room> [--at 0..1] [--other-way]` | a new wall across the room (across its longer side unless `--other-way`; clear of doorways), with a doorway between the two parts; the new room is `<room>+1` |
| `plan <file> <node> merge <room> <room>` | the second room becomes part of the first |
| `plan <file> <node> door add\|remove <room> <room>` | a doorway between two rooms on the wall they share (1.3 m, or 1.1 m where that's all there is), or none |
| `plan <file> <node> door leaf <room> <room> on\|off` · `door swing <room> <room>` | a door in the doorway or an open doorway; the door swings into the other room |
| `plan <file> <node> stairs [<n>] [--move dx,dz] [--turn-round] [--quarter-turn]` | turn a house's flight round (it climbs the other way, from the same place) or a quarter (about its middle, into a room big enough: merge first), and/or move a staircase (the nth: `interior --json` lists them on each storey) by project metres: a house's flight anywhere in its room (it keeps its back to the nearer wall), a block's or tenement's staircase sideways along the front wall, its walls with it, on every storey |
| `plan <file> <node> generated` | back to the generator's rooms (the drawn plan is dropped; names, kinds and furniture edits stay) |
| `catalogue [--project <file>]` | the furniture catalogue by category: built-in, yours, and a project's own `catalogues/` folder |
| `styles` | the building styles |
| `properties [--kind building]` | the keys `set` understands |

## Example: a real street
```bash
tecton new prozna.tct
tecton osm import prozna.tct --around 52.2368,21.0040 --radius 150 --baltic-drive --name "Ulica Próżna" --terrain
tecton render prozna.tct --out prozna.png
tecton export prozna.tct --out out/prozna
```
Map data © OpenStreetMap contributors, ODbL 1.0: keep the attribution with anything you publish.

## Example: a street in five commands
```bash
tecton new street.tct --name "Ulica Próżna"
tecton add building street.tct --name "Kamienica 12" --rect 22x14 --levels 5 --style kamienica
tecton add building street.tct --name "Kamienica 14" --rect 18x14 --at 20,0 --levels 4
tecton set street.tct "Kamienica 14" decay=0.4 start_year=1902
tecton export street.tct --out out/street
```
The two tenements touch, so each gets a firewall on the shared side, with no windows into the neighbour.
