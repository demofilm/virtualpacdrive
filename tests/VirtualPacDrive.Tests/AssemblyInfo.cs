// The tests share things that exist once per machine (the shared memory of the PacDrive DLL, environment variables, TCP ports):
// they run one after the other. The whole suite takes a few seconds.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
