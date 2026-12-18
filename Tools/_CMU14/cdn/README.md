# RuCM delta uploads

The standard Publish workflow downloads both GitHub artifacts as before. The uploader
reuses compressed ZIP members from the latest public build and the new Linux server ZIP.
It sends a gzip stream of literals and references in 4 MiB chunks. The receiver checks
the stream SHA-256 and both ZIP digests before posting either archive to Robust.Cdn.
The workflow retains ownership of start and finish. No engine or launcher changes.

## Installation on Debian

* Install Python 3.11+ and gunicorn. Install cdn_delta.py and cdn_receiver.py from the
  parent folder as root-owned files in /opt/rucm-delta. The service binds the release
  directory read-only. Check the source path and the loopback CDN port in the unit and receiver.
* Create /etc/rucm-delta.env (root, 0600) containing DELTA_AUTH_SHA256 set to the lowercase
  SHA-256 hex digest of the exact Authorization header value including the Bearer prefix
  and one space, without a newline. Recompute and restart the unit on token rotation.
* Install rucm-delta.service under /etc/systemd/system, reload systemd and enable the unit.
  Include rucm-delta.conf inside the cdn.rumc.dev HTTPS server. Validate nginx before reload.
  Keep one synchronous worker and one publishing workflow at a time. Reserve 4 GiB of disk
  for reconstruction. The worker needs no write access to the existing CDN files.
* Use cdn_delta.upload with verify=True for a dry run. Never use a production token with
  a test host. The verify endpoint reconstructs both files and discards them without
  contacting publish/file. Check both returned digests and the printed transfer size.

## Recovery

Set the production Actions variable PUBLISH_DELTA to 0 to revert to full uploads.
A missing index, a patch larger than 256 MiB, or a failed staging request falls back
automatically. Failure during apply stops the workflow. Inspect the manifest and rerun
Publish from the start for an incomplete version. Never manually finish a partial pair.
To retire the receiver, remove the nginx include, validate and reload nginx, then disable
and stop rucm-delta.service. Other publish workflows are unchanged.
