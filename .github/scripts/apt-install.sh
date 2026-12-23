#!/usr/bin/env bash
# Installs apt packages on a GitHub runner: apt-install.sh <package>...
#
# Every download has a time limit and is tried three times, because a mirror can trickle: one sent 30 MB at 108 kB/s and
# held a Gpu shard for almost 5 minutes, where other shards took 10 to 30 s (#360). apt's own timeout only ends a connection
# that sends nothing. A retry keeps what has arrived, and the last one has the longest limits, for a network that is
# slow everywhere. A download that never works fails the job, after about 10 minutes at most.
#
# Not a cache of the packages: its first fill, and each one after a new package version or runner image, would still
# need these limits.
set -euo pipefail

if [ $# -eq 0 ]; then
  echo "::error::apt-install.sh needs the packages to install."
  exit 1
fi

attempt=0
for limit in 60 60 180; do
  attempt=$((attempt + 1))
  lists=$((limit * 3 / 4))
  [ "$attempt" -eq 1 ] || sleep 5
  if [ "$attempt" -eq 2 ] && [ -f /etc/apt/apt-mirrors.txt ]; then
    # The runner image lists Azure's mirror first and Ubuntu's own archive after it: ask Azure last from here on.
    sudo sed -i -E '/azure/ s/priority:[0-9]+/priority:9/' /etc/apt/apt-mirrors.txt
  fi

  # A third-party list on the runner image (packages.microsoft.com) sometimes answers 403. The packages come from
  # Ubuntu's archive, so carry on with the lists there are; if those are too old, the download fails and is retried.
  sudo timeout -k 5 "$lists" apt-get update ||
    echo "::warning::apt-get update failed or took over $lists s (attempt $attempt of 3); using the lists it has."

  # Only the download is timed: stopping dpkg half way would leave the packages broken.
  if sudo timeout -k 5 "$limit" apt-get install -y --no-install-recommends --download-only "$@"; then
    sudo apt-get install -y --no-install-recommends --no-download "$@"
    exit 0
  fi

  echo "::warning::Downloading the apt packages failed or took over $limit s (attempt $attempt of 3)."
done

echo "::error::Could not download the apt packages in 3 attempts: $*. See apt's errors above: a mirror that is down or very slow needs a rerun later, a package it cannot find a new name."
exit 1
