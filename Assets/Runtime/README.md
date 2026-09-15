# NetworkStateManager

Prerelease server-authoritative state, client prediction and rigidbody rollback for Unity. Applications supply their own game state, inputs, events, player ownership policy and world restoration callbacks.

Requires Unity 6000.6, Netcode for GameObjects 2.13.2, Collections 6.6.0 and MemoryPack 1.21.4. Unity dependencies are declared in `package.json`. Install MemoryPack through NuGetForUnity before importing this package; it supplies MemoryPack.Core and the source generator. Remove an older MemoryPack Git package and manually copied Unsafe DLL first.

- [Installation and API contracts](https://github.com/xaroth8088/NetworkStateManager/blob/main/README.md)
- [Complete getting-started example](https://github.com/xaroth8088/NetworkStateManager/blob/main/docs/getting-started.md)
- [Dependency versions and migration](https://github.com/xaroth8088/NetworkStateManager/blob/main/docs/dependencies.md)
- [Standalone tests and coverage](https://github.com/xaroth8088/NetworkStateManager/blob/main/docs/testing.md)
- [Changelog](https://github.com/xaroth8088/NetworkStateManager/blob/main/CHANGELOG.md)

Use matching schemas/builds on every peer and one simulation/type schema per process. NSM controls Unity's global physics and RNG; reconciliation does not establish cross-machine physics determinism. This package contains the library; its standalone test project lives in the source repository.

The library is MIT licensed; see [LICENSE.md](LICENSE.md) and [third-party notices](THIRD_PARTY_NOTICES.md).
