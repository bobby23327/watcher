PYTHON ?= python3
.PHONY: run test test-python test-director test-browser check doctor
run:
	$(PYTHON) -m voicebench.server
check:
	$(PYTHON) -m compileall -q voicebench tests
	@for file in web/*.js; do node --check "$$file" || exit 1; done
	@for file in *.command; do bash -n "$$file" || exit 1; done
test-python:
	$(PYTHON) -m unittest discover -s tests -p 'test_*.py' -v
test-director:
	node tests/test_director_core.js
test: check test-python test-director
test-browser:
	$(PYTHON) tests/browser_bridge_check.py
doctor:
	$(PYTHON) -m voicebench.maintenance doctor
