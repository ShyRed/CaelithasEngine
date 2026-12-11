# One Transport seam, with RakNet as the default network adapter

Networking talks to a `Transport` interface. The interface carries connections with three delivery modes: reliable-ordered, unreliable-sequenced and unreliable. The engine ships two adapters:

- **Loopback**, for in-process play and tests.
- **RakNet**, through BRUTAL, for LAN and internet. RakNet brings NAT punch-through and LAN discovery.

Games can add others (Steam Networking Sockets, LiteNetLib, QUIC) by implementing the interface.

RakNet upstream is archived, but BRUTAL maintains the binding, and two real adapters make the seam real rather than hypothetical. Unreliable channels are needed from the start: Voice Chat and high-rate poses must not wait behind lost reliable packets.
