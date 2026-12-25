export interface Coordinates {
  latitude: number
  longitude: number
}

export interface GpsCoordinates extends Coordinates {
  accuracyMeters?: number
}

const EARTH_RADIUS_KM = 6371.0
const KM_PER_DEGREE_LAT = 111.045

function toRadians(degrees: number): number {
  return (degrees * Math.PI) / 180
}

/** Great-circle distance in kilometers using the Haversine formula. */
export function calculateDistanceKm(from: Coordinates, to: Coordinates): number {
  const dLat = toRadians(to.latitude - from.latitude)
  const dLon = toRadians(to.longitude - from.longitude)
  const lat1 = toRadians(from.latitude)
  const lat2 = toRadians(to.latitude)

  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.sin(dLon / 2) ** 2 * Math.cos(lat1) * Math.cos(lat2)

  return EARTH_RADIUS_KM * 2 * Math.atan2(Math.sqrt(a), Math.sqrt(1 - a))
}

/** Format distance for display: 1 decimal under 10 km, rounded integer at or above 10 km. */
export function formatDistanceKm(distanceKm?: number | null): string | null {
  if (typeof distanceKm !== 'number' || !Number.isFinite(distanceKm) || distanceKm < 0) {
    return null
  }
  const value = distanceKm < 10 ? (Math.round(distanceKm * 10) / 10).toFixed(1) : `${Math.round(distanceKm)}`
  return `${value} km`
}

export interface GeoJsonPolygonFeature {
  type: 'Feature'
  properties: Record<string, never>
  geometry: {
    type: 'Polygon'
    coordinates: Array<Array<[number, number]>>
  }
}

export interface GeoJsonFeatureCollection {
  type: 'FeatureCollection'
  features: GeoJsonPolygonFeature[]
}

/** Build a GeoJSON polygon approximating a circle of radiusKm around center. */
export function createRadiusCircleGeoJson(
  center: Coordinates,
  radiusKm: number,
  steps = 64,
): GeoJsonPolygonFeature {
  const latDelta = radiusKm / KM_PER_DEGREE_LAT
  const cosLat = Math.max(Math.cos(toRadians(center.latitude)), 0.01)
  const lonDelta = radiusKm / (KM_PER_DEGREE_LAT * cosLat)

  const ring: Array<[number, number]> = []
  for (let i = 0; i <= steps; i += 1) {
    const angle = (i / steps) * Math.PI * 2
    ring.push([
      center.longitude + lonDelta * Math.cos(angle),
      center.latitude + latDelta * Math.sin(angle),
    ])
  }

  return {
    type: 'Feature',
    properties: {},
    geometry: {
      type: 'Polygon',
      coordinates: [ring],
    },
  }
}

/** Safely read saved search coordinates from sessionStorage. */
export function readSavedSearchCoordinates(): Coordinates | undefined {
  try {
    const raw = sessionStorage.getItem('vehicle-search-filters')
    if (!raw) return undefined
    const parsed = JSON.parse(raw) as Partial<Coordinates>
    if (
      typeof parsed.latitude === 'number' &&
      Number.isFinite(parsed.latitude) &&
      typeof parsed.longitude === 'number' &&
      Number.isFinite(parsed.longitude)
    ) {
      return { latitude: parsed.latitude, longitude: parsed.longitude }
    }
    return undefined
  } catch {
    return undefined
  }
}
