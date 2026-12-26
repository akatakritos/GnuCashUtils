---
id: Gnu-a6y9
status: closed
deps: []
links: []
created: 2026-03-07T00:31:16Z
type: task
priority: 2
assignee: Matt Burke
---
# Github CI/CD

We should set up a CI system to run builds on push to master.

1. Add scripts to the scripts directory for all builds, I don't want to manage
   a bunch of control flow in yml files. 
2. Add the github actions yml to run the build and test on push to master
3. Make sure it uses dependency caching

