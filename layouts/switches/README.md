# Switch port layouts

One JSON file per switch model. Inventory draws the front and rear of a switch after the layout of its model in the
*Switch ports* view of the network map; in a stack every member gets the layout of its own model. Without a layout the
arrangement is estimated. The files are embedded into the server at build time; new or corrected layouts come by pull
request, and the test `SwitchLayoutTests` checks every file.

A layout can also be made in Inventory itself, under *Network map → Switch ports → Switch layouts*: the editor
previews the draft on a real switch and, for a switch without a layout, starts from the ports it reports. Such own
layouts are kept in the database and apply before the files here. *Download as JSON* writes one in the format of these
files, ready to be added here unchanged; check its `source` and `note` first.

```json
{
  "name": "HPE 2920-48G, 2920-48G-PoE+",
  "models": ["J9728A", "J9729A", "2920-48G", "2920-48G-PoE+"],
  "source": "snmp",
  "note": "For maintainers: what was checked, what is still open.",
  "front": [
    { "ports": "1-44", "kind": "rj45", "rows": 2, "columns": 6 },
    { "ports": "45-48", "kind": "combo", "rows": 2, "columns": 2, "join": true }
  ],
  "rear": [
    { "bay": "A", "ports": "A1-A2", "kind": "sfpp" },
    { "part": "stacking" },
    { "part": "psu", "apart": true },
    { "part": "fans" }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `name` | Shown above the drawing. |
| `models` | Product numbers and model names, one word each. A layout applies when the model the switch reports (e.g. `HP J9729A 2920-48G-POE+ Switch`) contains one of them as a whole word. Only when the switch reports no product number and no single word is unique, a model may be several words with single spaces between them, which must appear in this order: `5710 24SFP+` matches `HPE 5710 24SFP+ 6QS+/2QS28 Switch`, while `24SFP+` alone would also match other models with 24 SFP+ ports. In the editor such a model is written in quotes. When models of several layouts match, the one with the most words wins (so an own layout for `5710` does not hide `5710 24SFP+`), and among equally long ones own layouts come first. Every model may appear in one file only. |
| `source` | `photo` (arrangement checked on photos), `snmp` (ports, modules and power supplies checked on switches over SNMP) or `datasheet` (from the vendor's data, groups not yet checked). Shown next to the name. |
| `names` | How the switch names its ports: `{m}` is the stack member (1 for a single switch), `{n}` the port number. The first pattern the switch reports wins. Default `["{n}", "{m}/{n}"]` (ProCurve/ArubaOS-Switch); Comware uses `Ten-GigabitEthernet{m}/0/{n}`, AOS-CX `{m}/1/{n}`, the HP 1810-24G v2 `Port {n}`, the V1810-48G `Port: {n} Gigabit - Level`. Several spaces count as one: the 1810-24G v2 reports `Port  1` to `Port 26`. |
| `front`, `rear` | The items from left to right as seen from that side. |

Items:

| Field | Meaning |
| --- | --- |
| `ports` | Port numbers of at most four digits: `1-44`, `49`, `A1-A4`, several separated by commas. |
| `kind` | `rj45`, `sfp`, `sfpp` (SFP+), `sfp28`, `qsfp` (QSFP+), `qsfp28`, or `combo` for dual-personality ports: an RJ45 jack and an SFP cage of the same number side by side, only one active. |
| `rows` | 1, 2 or 3, numbered down each column: with two rows the odd ports are on top and the even ones below, with three rows 1, 2, 3 are one column (Aruba CX 8325). |
| `columns` | Columns per group (up to 128); the ports continue in the next group. 0 or missing: one group. |
| `names` | Own name patterns for this block, e.g. `["FortyGigE{m}/0/{n}"]` for QSFP+ ports. |
| `apart` | A wider gap before the item. |
| `join` | No gap: the item continues the group before it (e.g. 45-48 completing the last group of twelve). |
| `below` | The ports form a second row under the item before it, numbered row by row: on the ProCurve 2610, 49-50 (RJ45) on top and 51-52 (SFP) below. Both items have one row, as many ports and no `columns` that would split them into groups. |
| `bottom` | An item with one row sits at the height of the lower row instead of the upper one, e.g. the 10GBASE-T ports of the HPE 1950 beside a column of SFP+ ports. |
| `bay` | A module bay with its label (`A`); its `ports` are those of the module. A bay the switch reports as empty is drawn empty; otherwise ports it does not report stay hatched. |
| `part` | A part without ports: `psu`, `rps`, `fans`, `stacking`. With `number` when there are several (power supply 1 and 2); the state comes from the parts the switch reports. `mgmt` is the jack of the management port: the management port the switch reports (`oobm`, `M-GigabitEthernet0/0/0`, `mgmt`) is drawn there, in a stack at the first member, since a stack reports only one. |

Which ports carry stacking or IRF does not belong in a layout: the switch reports that itself. Nor do split QSFP ports
(breakout): a `qsfp` or `qsfp28` cage whose lanes the switch reports (`1/1/49:1` to `:4` on Aruba CX,
`Ten-GigabitEthernet1/0/50:1` on Comware, named like the block's or the layout's ports with `:1` to `:8`) is drawn split
into its lanes once one of them is in use or the cage itself is not reported; otherwise the lanes stay hidden.
