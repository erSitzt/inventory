# sysObjectID table

Which model a network device is, by the sysObjectID it reports over SNMP (`1.3.6.1.2.1.1.2.0`). Inventory reads the
model name, part number, serial number and firmware of a device from the first source that has a value:

1. a MIB of the device itself (printers, UPS, Synology, APC),
2. the chassis entry of the ENTITY-MIB (`entPhysicalClass` = 3): description, model name, serial number, software revision,
3. this table,
4. a pattern for the sysDescr of known device families (Comware, ProCurve/ArubaOS-Switch, HP Web-Smart), in
   `src/Inventory.Core/DeviceModels.cs`.

The table is for devices without ENTITY-MIB, such as the HP 1810 and 1820. The files are embedded into the server at
build time; new or corrected entries come by pull request, and the test `DeviceModelTests` checks every file.

```json
[
  {
    "oid": "1.3.6.1.4.1.11.2.3.7.11.168",
    "name": "HP 1820-24G",
    "partNumber": "J9980A",
    "note": "For maintainers: where the OID comes from, what is still open."
  }
]
```

| Field | Meaning |
| --- | --- |
| `oid` | The sysObjectID, numeric, without a leading dot. Every OID may appear once in all files. |
| `name` | Model name as shown in Inventory, without a trailing "Switch". |
| `partNumber` | The vendor's part number (product number, SKU). |
| `note` | Optional, for maintainers: the source of the entry. Not shown. |

Only add OIDs that a device reported or that the vendor's MIB defines (for HPE: `HP-ICF-OID` for ProCurve/Aruba,
`HH3C-PRODUCT-ID-MIB` for Comware); name the source in `note`.

Entries of your own that should not wait for a release go to **Settings › Device models** (one per line,
`sysObjectID = model name; product number`); they take precedence over these files. A device page offers its model
and product number as such an entry.
