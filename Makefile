# Avoid selecting a beta toolchain when a stable Xcode is also installed.
ifneq ($(wildcard /Applications/Xcode.app/Contents/Developer),)
export DEVELOPER_DIR ?= /Applications/Xcode.app/Contents/Developer
endif
export DOTNET_CLI_TELEMETRY_OPTOUT ?= 1
export DOTNET_NOLOGO ?= 1

.PHONY: app run test test-tools test-swift wt-stable-releases release-plan
app:
	./scripts/build-app.sh
run: app
	open dist/TeBeCoTerm.app
test: test-tools test-swift
test-tools:
	@set -e; for suite in scripts/tests/*Tests.cs; do dotnet run --file "$$suite"; done
test-swift:
	xcrun swift test --disable-automatic-resolution

wt-stable-releases:
	@dotnet run --file scripts/wt_stable_releases.cs

release-plan:
	@dotnet run --file scripts/release_picker.cs -- "$${REPO:?use make release-plan REPO=ORG/NAME}"

.PHONY: ci ci-app
ci: test-tools ci-app
ci-app: test-swift app
	./scripts/verify-app.sh
