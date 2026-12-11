---
"switchboard": minor
---
Switchboard has a signed apt repository for Ubuntu 24.04+ and Debian 13+ (amd64 and arm64) at
https://tinyrobotcompany.github.io/apt: add it once (the commands are in the README and on that page), then
`sudo apt install switchboard`, and later `sudo apt upgrade` installs new releases. The repository keeps the 3 newest
versions. Every release checks, before publishing, that apt verifies the repository's signature and installs the new
version in clean Ubuntu and Debian containers.
