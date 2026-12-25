#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

mode="build"
run_tests=1
configuration="Debug"
app_args=()

usage() {
    cat << 'EOF'
Usage: ./scripts/build.sh [build|test|run] [options] [-- <app args>]

Commands:
  build             Build RootModuleVault.slnx and run Core tests (default)
  test              Build (unless --no-build) and run Core tests
  run               Build RootModuleVault.slnx and launch the desktop app

Options:
  --no-test         Skip running tests during build
  --no-build        Skip building before test or run
  -c, --configuration <Debug|Release>
                    Build configuration (default: Debug)
  -h, --help        Show this help
EOF
}

no_build=0
while [[ $# -gt 0 ]]; do
    case "$1" in
        build|test|run)
            mode="$1"
            shift
            ;;
        --no-test)
            run_tests=0
            shift
            ;;
        --no-build)
            no_build=1
            shift
            ;;
        -c|--configuration)
            if [[ $# -lt 2 ]]; then
                echo "Missing value for $1" >&2
                exit 2
            fi
            configuration="$2"
            if [[ "$configuration" != "Debug" && "$configuration" != "Release" ]]; then
                echo "Invalid configuration '$configuration'. Expected Debug or Release." >&2
                exit 2
            fi
            shift 2
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        --)
            shift
            app_args=("$@")
            break
            ;;
        *)
            echo "Unknown argument: $1" >&2
            usage >&2
            exit 2
            ;;
    esac
done

slnx="RootModuleVault.slnx"
app_project="src/RootModuleVault.Desktop"

if [[ "$mode" == "run" ]]; then
    if [[ "$no_build" -eq 0 ]]; then
        dotnet build "$slnx" -c "$configuration"
    fi
    dotnet run --project "$app_project" -c "$configuration" --no-build -- "${app_args[@]}"
    exit 0
fi

if [[ "$no_build" -eq 0 ]]; then
    dotnet build "$slnx" -c "$configuration"
fi

if [[ "$mode" == "test" || "$run_tests" -eq 1 ]]; then
    dotnet test tests/RootModuleVault.Core.Tests -c "$configuration" --no-build
fi
