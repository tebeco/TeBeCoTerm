# Avoid selecting a beta toolchain when a stable Xcode is also installed.
ifneq ($(wildcard /Applications/Xcode.app/Contents/Developer),)
export DEVELOPER_DIR ?= /Applications/Xcode.app/Contents/Developer
endif
.PHONY: app run test wt-stable-releases wt-release-plan
app:
	./scripts/build-app.sh
run: app
	open dist/TeBeCoTerm.app
test:
	python3 -B -m unittest discover -s scripts/tests
	xcrun swift test --disable-automatic-resolution

wt-stable-releases:
	@python3 scripts/wt_stable_releases.py

wt-release-plan:
	@python3 -B -m scripts.wt_release_picker

.PHONY: ci
ci: test app
	./scripts/verify-app.sh
