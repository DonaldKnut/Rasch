# Licensing and Partnership Dependencies

| Capability | Own the software | Institutional partner needed | Own authorisation likely needed (to verify) |
|---|---|---|---|
| Ledger, transaction engine, routing, reconciliation, risk rules, APIs, dashboards | Yes | No | No, while partners hold funds |
| Holding customer/merchant funds | Ledger only | Licensed bank (trust/settlement accounts) | CBN licence if Rasch becomes custodian |
| Virtual accounts / transfer collections | Integration | Partner bank or processor | Possibly PSSP or similar |
| Direct NIP / NIBSS | Adapter | NIBSS membership or sponsor | Switching/processing licence or sponsorship |
| Card acquiring | Integration + partner tokenisation | Acquirer, scheme membership | PCI DSS + CBN category |
| Wallets / stored value / mobile money | Yes | Bank | MMO / PSB licence or partner's licence |
| International remittance | Adapters | Correspondents, PAPSS participants | IMTO |
| FX conversion | Quote + accounting engine | Licensed FX counterparty | Per CBN FX framework |
| Stablecoins / custody | Adapters | Licensed custodian | SEC VASP registration (ISA 2025) + CBN position |
| ATMs / switching | Channel module | Schemes, sponsor bank, certified vendor, HSM provider | PTSP/switching, PCI PIN, scheme certification |
| Data protection | Controls | — | NDPA compliance, NDPC registration |
| AML/CFT | Case management | — | NFIU registration/reporting |

## Blocked integrations

| Integration | Blocker | Next action |
|---|---|---|
| First payment partner (Phase 6) | No partner agreement | Shortlist licensed partners; start commercial and legal diligence |
| NIBSS direct | Licence/sponsorship | Defer; go via partner |
| Card acquiring | Acquirer + PCI programme | Defer past MVP |
