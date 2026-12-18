# Compliance Requirements (engineering view)

No compliance status is claimed. This lists what the platform must be able to support.

## Data protection (NDPA 2023)
- Lawful basis and purpose recorded per personal-data category.
- Data minimisation: identity documents stay with the KYC provider where possible; store references and results.
- Field-level encryption for PII; access logged.
- Data subject requests: export and erasure workflows, reconciled against financial record-retention duties.
- Breach detection and notification runbook.

## AML/CFT
- Customer and business due diligence records with risk rating.
- Sanctions/PEP screening integration at onboarding and on payout counterparties.
- Transaction monitoring rules (deterministic) with documented thresholds.
- Case management with immutable decision history; suspicious activity reporting workflow.
- Record retention per applicable regulation (period to confirm).

## Financial controls
- Immutable ledger; maker-checker on adjustments; daily close; reconciliation evidence retained.
- Segregation of customer funds from platform revenue in the chart of accounts.

## Security
- PCI DSS scope minimisation (no PAN/CVV storage; partner tokenisation).
- CBN cybersecurity framework alignment; ISO 27001 as organisational target.
- Audit trail for privileged access and configuration changes.

## Reporting
- Regulatory and partner reports generated from the ledger and reconciliation data, never from caches.
