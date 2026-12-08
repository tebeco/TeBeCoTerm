# Avoid selecting a beta toolchain when a stable Xcode is also installed.
ifneq ($(wildcard /Applications/Xcode.app/Contents/Developer),)
export DEVELOPER_DIR ?= /Applications/Xcode.app/Contents/Developer
endif
.PHONY: app run test test-tools test-swift wt-stable-releases release-plan
app:
	./scripts/build-app.sh
run: app
	open dist/TeBeCoTerm.app
test: test-tools test-swift
test-tools:
	python3 -B -m unittest discover -v -s scripts/tests
test-swift:
	xcrun swift test --disable-automatic-resolution

wt-stable-releases:
	@python3 -B -m scripts.wt_stable_releases

release-plan:
	@python3 -B -m scripts.release_picker "$${REPO:?use make release-plan REPO=ORG/NAME}"

.PHONY: ci ci-app
ci: test-tools ci-app
ci-app: test-swift app
	./scripts/verify-app.sh
