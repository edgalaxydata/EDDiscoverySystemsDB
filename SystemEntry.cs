namespace EDDiscoverySystemsDB;

public readonly record struct SystemEntry(long SystemAddress, long NameId, int SectorId, int X, int Y, int Z, int Info);
