import { useEffect, useMemo, useRef, useState } from 'react'
import {
  type GeoJSONSource,
  LngLatBounds,
  Map as MapLibreMap,
  Marker,
  setWorkerUrl,
} from 'maplibre-gl'
import maplibreWorkerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url'
import { LocateFixed, MapPinned, Minus, Plus } from 'lucide-react'
import 'maplibre-gl/dist/maplibre-gl.css'
import type { Vehicle } from '@/types/vehicle.types'
import {
  calculateDistanceKm,
  createRadiusCircleGeoJson,
  type Coordinates,
  type GeoJsonFeatureCollection,
  type GeoJsonPolygonFeature,
  type GpsCoordinates,
} from '../lib/location'

const GOONG_STYLE_URL = 'https://tiles.goong.io/assets/goong_map_web.json'
const DEFAULT_CENTER: [number, number] = [106.7009, 10.7769]
const MAP_LOAD_TIMEOUT_MS = 15_000
const GOONG_MAPTILES_KEY = import.meta.env.VITE_GOONG_MAPTILES_KEY
const SEARCH_RADIUS_SOURCE_ID = 'search-radius-source'
const SEARCH_RADIUS_FILL_LAYER_ID = 'search-radius-fill'
const SEARCH_RADIUS_OUTLINE_LAYER_ID = 'search-radius-outline'
const USER_ACCURACY_SOURCE_ID = 'user-accuracy-source'
const USER_ACCURACY_FILL_LAYER_ID = 'user-accuracy-fill'
const EMPTY_COLLECTION: GeoJsonFeatureCollection = { type: 'FeatureCollection', features: [] }
const ANCHOR_FIT_MAX_DISTANCE_KM = 150
const DISTINCT_PIN_THRESHOLD_KM = 0.02

setWorkerUrl(maplibreWorkerUrl)

type MapStatus = 'loading' | 'ready' | 'missing-key' | 'unsupported' | 'error'

interface GoongVehicleMapProps {
  vehicles: Vehicle[]
  selectedVehicleId?: string
  userLocation?: GpsCoordinates
  searchCenter?: Coordinates
  cameraRequest?: Coordinates
  radiusKm?: number
  locating?: boolean
  onLocate?: () => void | Promise<boolean>
  onSelect?: (vehicle: Vehicle) => void
  compact?: boolean
}

interface VehicleMarker {
  marker: Marker
  element: HTMLButtonElement
}

function withGoongKey(url: string, key: string) {
  if (!url.startsWith('https://tiles.goong.io/')) return url
  const requestUrl = new URL(url)
  requestUrl.searchParams.set('api_key', key)
  return requestUrl.toString()
}

function markerLabel(vehicle: Vehicle) {
  return new Intl.NumberFormat('en-US', { notation: 'compact', maximumFractionDigits: 1 })
    .format(vehicle.pricePerDay)
}

function markerTypeIcon(vehicle: Vehicle) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg')
  svg.setAttribute('viewBox', '0 0 24 24')
  svg.setAttribute('width', '13')
  svg.setAttribute('height', '13')
  svg.setAttribute('fill', 'none')
  svg.setAttribute('stroke', 'currentColor')
  svg.setAttribute('stroke-width', '2')
  svg.setAttribute('stroke-linecap', 'round')
  svg.setAttribute('stroke-linejoin', 'round')
  svg.setAttribute('aria-hidden', 'true')
  const paths = vehicle.vehicleType === 'Motorbike'
    ? ['m18 14-1-3', 'm3 9 6 2a2 2 0 0 1 2-2h2a2 2 0 0 1 1.99 1.81', 'M8 17h3a1 1 0 0 0 1-1 6 6 0 0 1 6-6 1 1 0 0 0 1-1v-.75A5 5 0 0 0 17 5']
    : ['m21 8-2 2-1.5-3.7A2 2 0 0 0 15.646 5H8.4a2 2 0 0 0-1.903 1.257L5 10 3 8', 'M7 14h.01', 'M17 14h.01', 'M5 18v2', 'M19 18v2']
  for (const d of paths) {
    const path = document.createElementNS('http://www.w3.org/2000/svg', 'path')
    path.setAttribute('d', d)
    svg.append(path)
  }
  if (vehicle.vehicleType === 'Motorbike') {
    for (const cx of ['5', '19']) {
      const wheel = document.createElementNS('http://www.w3.org/2000/svg', 'circle')
      wheel.setAttribute('cx', cx)
      wheel.setAttribute('cy', '17')
      wheel.setAttribute('r', '3')
      svg.append(wheel)
    }
  } else {
    const body = document.createElementNS('http://www.w3.org/2000/svg', 'rect')
    body.setAttribute('x', '3')
    body.setAttribute('y', '10')
    body.setAttribute('width', '18')
    body.setAttribute('height', '8')
    body.setAttribute('rx', '2')
    svg.append(body)
  }
  return svg
}

function mapMessage(status: MapStatus) {
  if (status === 'missing-key') return 'Add a Goong Maptiles key to display the map.'
  if (status === 'unsupported') return 'This device cannot display the interactive map.'
  if (status === 'error') return 'The map could not load. Vehicle results are still available below.'
  return 'Loading the map…'
}

function ensureOverlayLayers(map: MapLibreMap) {
  if (!map.getSource(SEARCH_RADIUS_SOURCE_ID)) {
    map.addSource(SEARCH_RADIUS_SOURCE_ID, { type: 'geojson', data: EMPTY_COLLECTION })
    map.addLayer({
      id: SEARCH_RADIUS_FILL_LAYER_ID,
      type: 'fill',
      source: SEARCH_RADIUS_SOURCE_ID,
      paint: {
        'fill-color': '#287f7e',
        'fill-opacity': 0.08,
      },
    })
    map.addLayer({
      id: SEARCH_RADIUS_OUTLINE_LAYER_ID,
      type: 'line',
      source: SEARCH_RADIUS_SOURCE_ID,
      paint: {
        'line-color': '#287f7e',
        'line-width': 1.5,
        'line-opacity': 0.45,
        'line-dasharray': [3, 2],
      },
    })
  }

  if (!map.getSource(USER_ACCURACY_SOURCE_ID)) {
    map.addSource(USER_ACCURACY_SOURCE_ID, { type: 'geojson', data: EMPTY_COLLECTION })
    map.addLayer({
      id: USER_ACCURACY_FILL_LAYER_ID,
      type: 'fill',
      source: USER_ACCURACY_SOURCE_ID,
      paint: {
        'fill-color': '#287f7e',
        'fill-opacity': 0.14,
      },
    })
  }
}

export function GoongVehicleMap({
  vehicles,
  selectedVehicleId,
  userLocation,
  searchCenter,
  cameraRequest,
  radiusKm,
  locating = false,
  onLocate,
  onSelect,
  compact = false,
}: GoongVehicleMapProps) {
  const containerRef = useRef<HTMLDivElement>(null)
  const mapRef = useRef<MapLibreMap | null>(null)
  const markersRef = useRef(new Map<string, VehicleMarker>())
  const userLocationMarkerRef = useRef<Marker | null>(null)
  const searchPinMarkerRef = useRef<Marker | null>(null)
  const onSelectRef = useRef(onSelect)
  const onLocateRef = useRef(onLocate)
  const pendingRecenterRef = useRef(false)
  const hasFramedRef = useRef(false)
  const locatedVehicles = useMemo(
    () => vehicles.filter((vehicle) => vehicle.latitude != null && vehicle.longitude != null),
    [vehicles],
  )
  const [initialPosition] = useState<{ center: [number, number]; zoom: number }>(() => {
    const firstVehicle = locatedVehicles[0]
    const anchor = searchCenter ?? userLocation
    return {
      center: firstVehicle
        ? [firstVehicle.longitude!, firstVehicle.latitude!]
        : anchor
          ? [anchor.longitude, anchor.latitude]
          : DEFAULT_CENTER as [number, number],
      zoom: firstVehicle || anchor ? (compact ? 14 : 12) : 5,
    }
  })
  const [status, setStatus] = useState<MapStatus>(GOONG_MAPTILES_KEY ? 'loading' : 'missing-key')

  useEffect(() => {
    onSelectRef.current = onSelect
  }, [onSelect])

  useEffect(() => {
    onLocateRef.current = onLocate
  }, [onLocate])

  useEffect(() => {
    if (!containerRef.current) return
    if (!GOONG_MAPTILES_KEY) return

    let hasLoaded = false
    let map: MapLibreMap
    try {
      map = new MapLibreMap({
        container: containerRef.current,
        style: GOONG_STYLE_URL,
        center: initialPosition.center,
        zoom: initialPosition.zoom,
        minZoom: 4,
        maxZoom: 19,
        pitchWithRotate: false,
        dragRotate: false,
        touchPitch: false,
        attributionControl: false,
        transformRequest: (url) => ({ url: withGoongKey(url, GOONG_MAPTILES_KEY) }),
      })
    } catch {
      queueMicrotask(() => setStatus('unsupported'))
      return
    }
    mapRef.current = map
    hasFramedRef.current = false
    const preserveCamera = () => {
      hasFramedRef.current = true
      pendingRecenterRef.current = false
    }
    const container = containerRef.current
    container.addEventListener('pointerdown', preserveCamera)
    container.addEventListener('wheel', preserveCamera, { passive: true })
    const vehicleMarkers = markersRef.current

    const loadTimeout = window.setTimeout(() => {
      if (!hasLoaded) setStatus('error')
    }, MAP_LOAD_TIMEOUT_MS)
    map.once('load', () => {
      hasLoaded = true
      window.clearTimeout(loadTimeout)
      ensureOverlayLayers(map)
      window.requestAnimationFrame(() => {
        map.resize()
        window.requestAnimationFrame(() => setStatus('ready'))
      })
    })
    map.on('error', (event) => {
      if (!hasLoaded) {
        console.error('Goong map failed to load.', event.error)
        setStatus('error')
      }
    })

    const resizeObserver = new ResizeObserver(() => {
      // Hidden tabs have no layout size. Resize only when the map is visible,
      // including when the retained Search screen becomes active again.
      if (containerRef.current?.clientWidth && containerRef.current.clientHeight) map.resize()
    })
    resizeObserver.observe(containerRef.current)

    return () => {
      window.clearTimeout(loadTimeout)
      resizeObserver.disconnect()
      container.removeEventListener('pointerdown', preserveCamera)
      container.removeEventListener('wheel', preserveCamera)
      vehicleMarkers.forEach(({ marker }) => marker.remove())
      vehicleMarkers.clear()
      userLocationMarkerRef.current?.remove()
      userLocationMarkerRef.current = null
      searchPinMarkerRef.current?.remove()
      searchPinMarkerRef.current = null
      map.remove()
      mapRef.current = null
    }
  }, [initialPosition])

  useEffect(() => {
    const map = mapRef.current
    if (!map || status !== 'ready') return

    markersRef.current.forEach(({ marker }) => marker.remove())
    markersRef.current.clear()

    locatedVehicles.forEach((vehicle) => {
      const element = document.createElement('button')
      element.type = 'button'
      element.className = 'goong-vehicle-marker'
      element.setAttribute('aria-label', `Select ${vehicle.vehicleType.toLowerCase()} ${vehicle.name}, ${markerLabel(vehicle)} VND per day`)
      const type = document.createElement('span')
      type.className = 'goong-marker-type'
      const label = document.createElement('span')
      label.className = 'goong-marker-price'
      label.textContent = markerLabel(vehicle)
      element.append(markerTypeIcon(vehicle), type, label)
      if (onSelectRef.current) {
        element.addEventListener('click', () => onSelectRef.current?.(vehicle))
      }

      const coordinates: [number, number] = [vehicle.longitude!, vehicle.latitude!]
      const marker = new Marker({ element, anchor: 'bottom' })
        .setLngLat(coordinates)
        .addTo(map)
      markersRef.current.set(vehicle.id, { marker, element })
    })
  }, [locatedVehicles, status])

  useEffect(() => {
    const map = mapRef.current
    if (!map || status !== 'ready' || hasFramedRef.current) return
    const anchor = searchCenter ?? userLocation
    if (!locatedVehicles.length && !anchor) return
    // Fit once. Data refreshes and GPS readings must not take over the camera.
    hasFramedRef.current = true
    const bounds = new LngLatBounds()
    locatedVehicles.forEach((vehicle) => bounds.extend([vehicle.longitude!, vehicle.latitude!]))
    const padding = compact
      ? { top: 28, right: 28, bottom: 28, left: 28 }
      : { top: 134, right: 42, bottom: 150, left: 42 }
    let includeAnchor = false
    if (anchor && locatedVehicles.length > 0) {
      const nearestKm = locatedVehicles.reduce((nearest, vehicle) => {
        const dist = calculateDistanceKm(anchor, {
          latitude: vehicle.latitude!,
          longitude: vehicle.longitude!,
        })
        return Math.min(nearest, dist)
      }, Number.POSITIVE_INFINITY)
      includeAnchor = (radiusKm != null && radiusKm > 0) || nearestKm <= ANCHOR_FIT_MAX_DISTANCE_KM
    }

    if (locatedVehicles.length === 1) {
      if (includeAnchor && anchor) {
        bounds.extend([anchor.longitude, anchor.latitude])
        map.fitBounds(bounds, { padding, maxZoom: 14, duration: 0 })
      } else {
        map.easeTo({ center: bounds.getCenter(), zoom: compact ? 14 : 13, padding, duration: 0 })
      }
    } else if (locatedVehicles.length > 1) {
      if (includeAnchor && anchor) {
        bounds.extend([anchor.longitude, anchor.latitude])
      }
      map.fitBounds(bounds, { padding, maxZoom: 14, duration: 0 })
    } else if (anchor) {
      map.easeTo({ center: [anchor.longitude, anchor.latitude], zoom: 12, padding, duration: 0 })
    }
  }, [locatedVehicles, searchCenter, userLocation, radiusKm, compact, status])

  useEffect(() => {
    const map = mapRef.current
    if (!map || status !== 'ready' || !cameraRequest) return
    hasFramedRef.current = true
    map.easeTo({
      center: [cameraRequest.longitude, cameraRequest.latitude],
      zoom: 13,
      duration: 450,
    })
  }, [cameraRequest, status])

  useEffect(() => {
    markersRef.current.forEach(({ element }, vehicleId) => {
      element.classList.toggle('is-active', vehicleId === selectedVehicleId)
    })
  }, [selectedVehicleId, locatedVehicles, status])

  useEffect(() => {
    const map = mapRef.current
    if (!map || status !== 'ready' || !map.isStyleLoaded()) return

    ensureOverlayLayers(map)

    const radiusSource = map.getSource(SEARCH_RADIUS_SOURCE_ID) as GeoJSONSource | undefined
    if (radiusSource) {
      const radiusData: GeoJsonFeatureCollection | GeoJsonPolygonFeature =
        searchCenter && radiusKm != null && radiusKm > 0
          ? createRadiusCircleGeoJson(searchCenter, radiusKm)
          : EMPTY_COLLECTION
      radiusSource.setData(radiusData)
    }

    const accuracySource = map.getSource(USER_ACCURACY_SOURCE_ID) as GeoJSONSource | undefined
    if (accuracySource) {
      const accuracyMeters = userLocation?.accuracyMeters
      const accuracyData: GeoJsonFeatureCollection | GeoJsonPolygonFeature =
        userLocation && accuracyMeters != null && accuracyMeters >= 15 && accuracyMeters <= 2000
          ? createRadiusCircleGeoJson(userLocation, accuracyMeters / 1000)
          : EMPTY_COLLECTION
      accuracySource.setData(accuracyData)
    }
  }, [searchCenter, userLocation, radiusKm, status])

  useEffect(() => {
    const map = mapRef.current
    userLocationMarkerRef.current?.remove()
    userLocationMarkerRef.current = null
    if (!map || status !== 'ready' || !userLocation) return

    const element = document.createElement('div')
    element.className = 'goong-current-location'
    element.setAttribute('aria-label', 'Your current location')
    userLocationMarkerRef.current = new Marker({ element })
      .setLngLat([userLocation.longitude, userLocation.latitude])
      .addTo(map)

    if (pendingRecenterRef.current) {
      pendingRecenterRef.current = false
      map.easeTo({
        center: [userLocation.longitude, userLocation.latitude],
        zoom: 13,
        duration: 450,
      })
    }
  }, [userLocation, status])

  useEffect(() => {
    const map = mapRef.current
    searchPinMarkerRef.current?.remove()
    searchPinMarkerRef.current = null
    if (!map || status !== 'ready' || !searchCenter) return

    const showDistinctPin =
      !userLocation || calculateDistanceKm(userLocation, searchCenter) > DISTINCT_PIN_THRESHOLD_KM
    if (!showDistinctPin) return

    const element = document.createElement('div')
    element.className = 'goong-search-pin'
    element.setAttribute('aria-label', 'Selected search center')
    searchPinMarkerRef.current = new Marker({ element })
      .setLngLat([searchCenter.longitude, searchCenter.latitude])
      .addTo(map)
  }, [searchCenter, userLocation, status])

  const handleRecenter = () => {
    const map = mapRef.current
    if (userLocation && map) {
      map.easeTo({
        center: [userLocation.longitude, userLocation.latitude],
        zoom: 13,
        duration: 450,
      })
    }
    if (onLocateRef.current) {
      pendingRecenterRef.current = true
      void Promise.resolve(onLocateRef.current()).then((ok) => {
        if (ok === false) pendingRecenterRef.current = false
      })
    }
  }

  return (
    <div className={`goong-map-shell ${compact ? 'is-compact' : ''}`} aria-label="Map of matching vehicles">
      <div ref={containerRef} className="goong-map" role="region" aria-label="Interactive Goong map" />
      {status === 'ready' && (
        <div className="goong-map-zoom-controls" role="group" aria-label="Map zoom controls">
          {(onLocate || userLocation) && (
            <button
              type="button"
              className={locating ? 'is-locating' : undefined}
              aria-label="Center on my current location"
              title="Center on my current location"
              onClick={handleRecenter}
            >
              <LocateFixed size={compact ? 18 : 20} strokeWidth={2.2} aria-hidden="true" />
            </button>
          )}
          <button type="button" aria-label="Zoom in" title="Zoom in" onClick={() => mapRef.current?.zoomIn()}>
            <Plus size={compact ? 18 : 22} strokeWidth={2.5} aria-hidden="true" />
          </button>
          <button type="button" aria-label="Zoom out" title="Zoom out" onClick={() => mapRef.current?.zoomOut()}>
            <Minus size={compact ? 18 : 22} strokeWidth={2.5} aria-hidden="true" />
          </button>
        </div>
      )}
      <span className="goong-map-attribution" aria-label="Map data by Goong">© Goong</span>
      {status !== 'ready' && (
        <div className="goong-map-status" role={status === 'error' ? 'alert' : 'status'}>
          <MapPinned size={22} aria-hidden="true" />
          <span>{mapMessage(status)}</span>
        </div>
      )}
    </div>
  )
}
