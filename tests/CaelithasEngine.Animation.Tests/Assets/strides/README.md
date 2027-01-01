# Recorded and traced strides

`walk.clip` and `run.clip` are what `Cook` makes of the sample's `people/walk.clips` and `people/run.clips`: one stride of a person each, at 1.4 and 3 m/s. They are committed cooked, in plain git, so that the fast tests hold bodies against a real recording.

- **Source:** Riglet and others 2024, [10.6084/m9.figshare.25592865](https://doi.org/10.6084/m9.figshare.25592865.v1), CC0-1.0, the same as in the sample's `provenance.json`.
- **The horse:** `horse-walk.clip`, `horse-trot.clip` and `horse-canter.clip` are cooked from the sample's `animals/horse-*.clips`: one stride of a horse each, traced by us from Muybridge's plates of 1887 (public domain), MIT, as in `provenance.json`.
- **If `ClipFile.Version` changes,** cook the sample's Pack and take the clips out of it again.
