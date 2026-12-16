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
| `render <file> --out <png> [--width] [--height] [--top] [--yaw] [--pitch] [--node]` | a picture of the project (or one node), no GPU needed; `--top` is a plan facing north |
| `styles` | the building styles |
| `properties [--kind building]` | the keys `set` understands |

## Example: a street in five commands
```bash
tecton new street.tct --name "Ulica Próżna"
tecton add building street.tct --name "Kamienica 12" --rect 22x14 --levels 5 --style kamienica
tecton add building street.tct --name "Kamienica 14" --rect 18x14 --at 20,0 --levels 4
tecton set street.tct "Kamienica 14" decay=0.4 start_year=1902
tecton export street.tct --out out/street
```
The two tenements touch, so each gets a firewall on the shared side, with no windows into the neighbour.
