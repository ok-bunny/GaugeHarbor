#!/bin/zsh
set -eu
cd "${0:A:h}/.."
scratch=$(mktemp -d "${TMPDIR:-/tmp}/GaugeHarborTests.XXXXXXXX")
trap 'rm -rf -- "$scratch"' EXIT
xcrun clang -Wall -Wextra -Werror -c tests/RegistryFixture.c -o "$scratch/registry.o"
xcrun swiftc -warnings-as-errors -module-cache-path "${CLANG_MODULE_CACHE_PATH:-$scratch/cache}" \
    -import-objc-header tests/RegistryFixture.h app/Sources/{Models,Volumes}.swift \
    tests/Regression.swift "$scratch/registry.o" -framework IOKit -framework DiskArbitration -o "$scratch/check"
"$scratch/check"
xcrun clang -Wall -Wextra -Werror tests/ATAReport.c -o "$scratch/ata"
partial=$("$scratch/ata" partial)
[[ "$partial" == *42* && "$partial" == *未知* && "$partial" != *健康* ]]
[[ "$("$scratch/ata" bad-checksum)" == *校验失败* ]]
[[ "$("$scratch/ata" failing)" == *危险* && "$("$scratch/ata" pending)" == *危险* ]]
print 'Passed ATA status, threshold ID matching and invalid pages'
