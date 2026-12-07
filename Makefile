# Avoid selecting a beta toolchain when a stable Xcode is also installed.
ifneq ($(wildcard /Applications/Xcode.app/Contents/Developer),)
export DEVELOPER_DIR ?= /Applications/Xcode.app/Contents/Developer
endif
.PHONY: app run test
app:
	./scripts/build-app.sh
run: app
	open dist/TeBeCoTerm.app
test:
	xcrun swift test --disable-automatic-resolution

.PHONY: ci
ci: test app
	./scripts/verify-app.sh
