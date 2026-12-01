from pathlib import Path
from xml.etree import ElementTree


def read_engine_version() -> str:
    """Read the version the checked-out engine builds into its assemblies."""
    props = Path("RobustToolbox/MSBuild/Robust.Engine.Version.props")
    version = ElementTree.parse(props).findtext("./PropertyGroup/Version", default="").strip()
    if not version:
        raise ValueError(f"Missing engine version in {props}")
    return version
