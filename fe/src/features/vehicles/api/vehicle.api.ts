import apiClient from '@/shared/lib/axios'
import type { Vehicle, VehicleFilterParams, VehicleType } from '@/types/vehicle.types'

interface VehicleSearchItem {
  vehicleId: string
  vehicleType: VehicleType
  brand: string
  model: string
  seats: number
  transmission: string
  address: string
  location: { latitude: number; longitude: number }
  priceFrom: number
  averageRating: number
  totalReviews: number
  distanceKm: number | null
}

interface VehicleSearchPage {
  items: VehicleSearchItem[]
  totalPages: number
}

interface FleetVehicle {
  vehicleId: string
  vehicleType: VehicleType
  status: string
  brandName: string
  modelName: string
  plateNumber: string
  transmission: string
  seats: number
  primaryImageKey?: string | null
  primaryImageUrl?: string | null
  imageUrls?: string[]
  address: string
  location: { latitude: number; longitude: number }
}

interface Money { amount: number }
interface PricingPlan {
  hourlyRate?: Money | null
  weekdayRate: Money
  weekendRate: Money
  depositAmount: Money
}

async function searchAllPages(params: Record<string, string | number | undefined>): Promise<VehicleSearchItem[]> {
  const firstPage = await apiClient.get<VehicleSearchPage>('/search/vehicles', { params: { ...params, page: 1 } })
  const items = [...firstPage.data.items]
  for (let page = 2; page <= firstPage.data.totalPages; page += 1) {
    const { data } = await apiClient.get<VehicleSearchPage>('/search/vehicles', { params: { ...params, page } })
    items.push(...data.items)
  }
  return items
}

function mapVehicle(
  vehicle: Pick<FleetVehicle, 'vehicleId' | 'vehicleType' | 'status' | 'brandName' | 'modelName' | 'transmission' | 'seats' | 'address' | 'primaryImageKey' | 'primaryImageUrl' | 'imageUrls' | 'location'>,
  pricePerDay = 0,
  rating = 0,
  reviewCount = 0,
  depositAmount = 0,
): Vehicle {
  return {
    id: vehicle.vehicleId,
    vehicleType: vehicle.vehicleType,
    name: `${vehicle.brandName} ${vehicle.modelName}`,
    brand: vehicle.brandName,
    modelYear: undefined,
    transmission: vehicle.transmission.toLowerCase().includes('manual') ? 'MANUAL' : 'AUTOMATIC',
    seats: vehicle.seats,
    pricePerDay,
    imageUrl: vehicle.primaryImageUrl ?? (vehicle.primaryImageKey?.startsWith('http') ? vehicle.primaryImageKey : undefined),
    images: vehicle.imageUrls,
    rating,
    location: vehicle.address,
    latitude: vehicle.location.latitude,
    longitude: vehicle.location.longitude,
    features: [],
    isAvailable: vehicle.status.toLowerCase() === 'published',
    depositAmount,
    reviewCount,
  }
}

export const vehicleApi = {
  /** Search published vehicles through the real Search module API. */
  getVehicles: async (params?: VehicleFilterParams): Promise<Vehicle[]> => {
    // A radius of zero means an unrestricted search while still sending coordinates
    // so the backend computes and sorts vehicles by geodesic distance.
    const hasCoordinates = params?.latitude != null && params.longitude != null
    const radiusKm = hasCoordinates && (params?.radiusKm ?? 25) > 0 ? (params?.radiusKm ?? 25) : undefined
    const commonParams = {
        vehicleType: params?.vehicleType && params.vehicleType !== 'ALL' ? params.vehicleType : undefined,
        seats: params?.seats,
        transmission: params?.transmission === 'ALL' ? undefined
          : params?.transmission === 'AUTOMATIC' ? 'Auto'
            : params?.transmission === 'MANUAL' ? 'Manual' : undefined,
        minPrice: params?.minPrice,
        maxPrice: params?.maxPrice,
        latitude: hasCoordinates ? params.latitude : undefined,
        longitude: hasCoordinates ? params.longitude : undefined,
        radiusKm,
        pageSize: 100,
    }
    const search = params?.search?.trim()
    const brand = params?.brand?.trim()
    const model = params?.model?.trim()
    const requests = brand || model
      ? [searchAllPages({ ...commonParams, brand, model })]
      : search
        ? [
            searchAllPages({ ...commonParams, brand: search }),
            searchAllPages({ ...commonParams, model: search }),
          ]
        : [searchAllPages(commonParams)]
    const [pages, fleetVehicles] = await Promise.all([
      Promise.all(requests),
      apiClient.get<FleetVehicle[]>('/fleet/vehicles', { params: { vehicleType: commonParams.vehicleType } })
        .then(({ data }) => data)
        .catch(() => [] as FleetVehicle[]),
    ])
    const covers = new Map(fleetVehicles.map((vehicle) => [vehicle.vehicleId, vehicle.primaryImageUrl]))
    const results = new Map<string, VehicleSearchItem>()
    pages.forEach((items) => items.forEach((vehicle) => results.set(vehicle.vehicleId, vehicle)))

    const matchingResults = search && (brand || model)
      ? [...results.values()].filter((vehicle) => `${vehicle.brand} ${vehicle.model}`.toLowerCase().includes(search.toLowerCase()))
      : [...results.values()]

    const mapped = matchingResults.map((vehicle) => ({
      ...mapVehicle({
        vehicleId: vehicle.vehicleId,
        vehicleType: vehicle.vehicleType,
        status: 'Published',
        brandName: vehicle.brand,
        modelName: vehicle.model,
        transmission: vehicle.transmission,
        seats: vehicle.seats,
        address: vehicle.address,
        location: vehicle.location,
        primaryImageUrl: covers.get(vehicle.vehicleId),
      }, vehicle.priceFrom, vehicle.averageRating, vehicle.totalReviews),
      distanceKm: typeof vehicle.distanceKm === 'number' && Number.isFinite(vehicle.distanceKm)
        ? vehicle.distanceKm
        : undefined,
    }))

    if (requests.length > 1 && hasCoordinates) {
      mapped.sort((a, b) => {
        const distA = a.distanceKm ?? Number.POSITIVE_INFINITY
        const distB = b.distanceKm ?? Number.POSITIVE_INFINITY
        if (distA !== distB) return distA - distB
        return b.rating - a.rating
      })
    }

    return mapped
  },

  /** Load the fleet summary and pricing plan for one vehicle. */
  getVehicleById: async (id: string): Promise<Vehicle> => {
    const { data: vehicle } = await apiClient.get<FleetVehicle>(`/fleet/vehicles/${id}`)
    const { data: pricing } = await apiClient.get<PricingPlan>(`/pricing/vehicles/${id}`)
    return mapVehicle(
      vehicle,
      Math.min(pricing.weekdayRate.amount, pricing.weekendRate.amount),
      0,
      0,
      pricing.depositAmount.amount,
    )
  },
}

export const availabilityApi = {
  check: async (vehicleId: string, start: string, end: string): Promise<{ isAvailable: boolean; conflictReason?: string | null }> => {
    const { data } = await apiClient.get<{ isAvailable: boolean; conflictReason?: string | null }>(
      `/availability/vehicles/${vehicleId}/check`,
      { params: { start: new Date(start).toISOString(), end: new Date(end).toISOString() } },
    )
    return data
  },
}

export const pricingApi = {
  getPlan: async (vehicleId: string): Promise<PricingPlan> => {
    const { data } = await apiClient.get<PricingPlan>(`/pricing/vehicles/${vehicleId}`)
    return data
  },
  quote: async (vehicleId: string, start: string, end: string): Promise<{ total: Money; depositAmount: Money }> => {
    const { data } = await apiClient.post<{ total: Money; depositAmount: Money }>('/pricing/quotes', {
      vehicleId,
      startTime: new Date(start).toISOString(),
      endTime: new Date(end).toISOString(),
    })
    return data
  },
}
