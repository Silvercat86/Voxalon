export interface TransportPolicy {
  maximumMessageBytes: number;
}

const defaultMaximumMessageBytes = 64 * 1024;
const minimumMaximumMessageBytes = 1024;
const maximumMaximumMessageBytes = 1024 * 1024;

export function readTransportPolicy(environment: NodeJS.ProcessEnv = process.env): TransportPolicy {
  const configuredMaximum = environment.MAX_WS_MESSAGE_BYTES;
  const maximumMessageBytes = configuredMaximum === undefined ? defaultMaximumMessageBytes : Number(configuredMaximum);
  if (!Number.isInteger(maximumMessageBytes) || maximumMessageBytes < minimumMaximumMessageBytes ||
      maximumMessageBytes > maximumMaximumMessageBytes)
    throw new Error(`MAX_WS_MESSAGE_BYTES must be an integer between ${minimumMaximumMessageBytes} and ${maximumMaximumMessageBytes}`);

  return { maximumMessageBytes };
}
