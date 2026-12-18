#!/usr/bin/env bash
# Makes Dalamud reload the Echokraut dev plugin on XIV on Mac: deletes the dev DLL and writes it as a new file
# (a touch or an overwrite is not seen there). Use it after copying a new build into the dev load location.
# Usage: tools/e2e/mac/reload.sh
source "$(dirname "$0")/lib.sh"
eke2e_require_data
eke2e_py reload --data "$EKE2E_MAC_DATA"
