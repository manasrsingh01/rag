# Post-incident Review: Vault Share Outage
Date of incident: 14 May 2025. Severity: 2.
## What happened
The Vault file share was unavailable for 3 hours and 20 minutes. About 340 people could not open Restricted files.
## Cause
An expired TLS certificate on the storage gateway. The renewal job had been failing silently since April because its service account was disabled.
## Follow-up
Alerts now fire 21 days before any certificate expires. Priya Nandakumar owns this action.
