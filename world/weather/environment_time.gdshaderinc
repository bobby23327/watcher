// Standalone scenery uses engine time until its station supplies a simulation clock.
instance uniform float environment_seconds : instance_index(15) = -1.0;
#define ENVIRONMENT_TIME (environment_seconds >= 0.0 ? environment_seconds : TIME)
