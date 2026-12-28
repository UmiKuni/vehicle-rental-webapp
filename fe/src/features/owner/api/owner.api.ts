import apiClient from '@/shared/lib/axios'
import type { VehicleType } from '@/types/vehicle.types'

export interface OwnerBooking {
  id: string
  vehicleType: VehicleType
  vehicleId: string
  vehicleModel: string
  vehiclePlate: string
  startTime: string
  endTime: string
  status: string
  totalAmount: number
  createdAt: string
  purpose?: string
  purposeNote?: string | null
}

export interface OwnerVehicle {
  vehicleId: string
  vehicleType: VehicleType
  ownerId: string
  status: string
  brandId: string
  brandName: string
  modelId: string
  modelName: string
  plateNumber: string
  transmission: string
  seats: number
  primaryImageKey?: string | null
  primaryImageUrl?: string | null
  location: { latitude: number; longitude: number }
  address: string
}

export interface OwnerPage<T> {
  items: T[]
  totalCount: number
  page: number
  pageSize: number
  totalPages: number
}

export interface OwnerBookingDetail extends OwnerBooking {
  customerId: string
  customerName: string
  customerPhone: string
  ownerId: string
  pickupLocation: string
  totalRentAmount: number
  securityDepositAmount: number
  purpose?: string
  purposeNote?: string | null
}

export interface PublicRenterProfile { userId: string; fullName: string }

export interface OwnerRevenueReport {
  ownerId: string
  month: number
  year: number
  totalTrips: number
  grossRevenue: number
  platformCommissionTotal: number
  netEarnings: number
  trips: Array<{
    bookingId: string
    vehiclePlate: string
    vehicleModel: string
    startDate: string
    endDate: string
    grossRent: number
    platformCommission: number
    netIncome: number
  }>
}

export interface VehicleBrand { brandId: string; name: string }
export interface VehicleModel { modelId: string; brandId: string; name: string; vehicleType: VehicleType }
export interface OwnerVehicleImage { imageId: string; storageKey: string; url: string; isPrimary: boolean }
export interface OwnerPricingPlan {
  vehicleId: string
  hourlyRate: { amount: number; currency: string } | null
  weekdayRate: { amount: number; currency: string }
  weekendRate: { amount: number; currency: string }
  depositAmount: { amount: number; currency: string }
  kmLimit: number
  feeRules: Array<{ type: string; amount: { amount: number; currency: string } }>
}
export interface OwnerPricingInput {
  hourlyRate: number | null
  weekdayRate: number
  weekendRate: number
  depositAmount: number
  kmLimit: number
  overKmFee: number | null
  cleaningFee: number | null
}
export interface VehicleCalendarEntry {
  id: string
  vehicleId: string
  type: string
  startTime: string
  endTime: string
  expiresAt?: string | null
  bookingId?: string | null
  note?: string | null
}

export const ownerApi = {
  getBookings: async (page: number, pageSize: number, status?: string) =>
    (await apiClient.get<OwnerPage<OwnerBooking>>('/bookings/owner', {
      params: { page, pageSize, status: status || undefined },
    })).data,

  getBooking: async (bookingId: string) =>
    (await apiClient.get<OwnerBookingDetail>(`/bookings/${encodeURIComponent(bookingId)}`)).data,

  getVehicles: async (ownerId: string) =>
    (await apiClient.get<OwnerVehicle[]>(`/fleet/owners/${encodeURIComponent(ownerId)}/vehicles`)).data,

  getRevenue: async (month: number, year: number) =>
    (await apiClient.get<OwnerRevenueReport>('/reporting/owner/revenue', { params: { month, year } })).data,

  approveBooking: async (bookingId: string) =>
    apiClient.put(`/bookings/${encodeURIComponent(bookingId)}/approve`),

  rejectBooking: async (bookingId: string, reason: string) =>
    apiClient.put(`/bookings/${encodeURIComponent(bookingId)}/reject`, { reason }),

  ownerCancelBooking: async (bookingId: string, reason: string) =>
    apiClient.put(`/bookings/${encodeURIComponent(bookingId)}/owner-cancel`, { reason }),

  getPublicRenterProfile: async (userId: string) =>
    (await apiClient.get<PublicRenterProfile>(`/users/${encodeURIComponent(userId)}/public-profile`)).data,

  getBrands: async (vehicleType?: VehicleType) =>
    (await apiClient.get<VehicleBrand[]>('/fleet/brands', { params: { vehicleType } })).data,

  getModels: async (brandId?: string, vehicleType?: VehicleType) =>
    (await apiClient.get<VehicleModel[]>('/fleet/models', { params: { brandId: brandId || undefined, vehicleType } })).data,

  createVehicle: async (payload: {
    ownerId: string
    plateNumber: string
    brandId: string
    modelId: string
    vehicleType: VehicleType
    transmission: 'Auto' | 'Manual'
    seats: number
    latitude: number
    longitude: number
    address: string
  }) => (await apiClient.post<OwnerVehicle>('/fleet/vehicles', payload)).data,

  updateVehicle: async (vehicleId: string, payload: {
    brandId: string
    modelId: string
    vehicleType: VehicleType
    transmission: 'Auto' | 'Manual'
    seats: number
    latitude: number
    longitude: number
    address: string
  }) => (await apiClient.put<OwnerVehicle>(`/fleet/vehicles/${encodeURIComponent(vehicleId)}`, payload)).data,

  getVehiclePricing: async (vehicleId: string) =>
    (await apiClient.get<OwnerPricingPlan>(`/pricing/vehicles/${encodeURIComponent(vehicleId)}`)).data,

  configurePricing: async (vehicleId: string, ownerId: string, prices: OwnerPricingInput) => {
    const vnd = (amount: number) => ({ amount, currency: 'VND' })
    return (await apiClient.put<OwnerPricingPlan>(`/pricing/vehicles/${encodeURIComponent(vehicleId)}`, {
      hourlyRate: prices.hourlyRate === null ? null : vnd(prices.hourlyRate),
      weekdayRate: vnd(prices.weekdayRate),
      weekendRate: vnd(prices.weekendRate),
      depositAmount: vnd(prices.depositAmount),
      kmLimit: prices.kmLimit,
      overKmFee: prices.overKmFee === null ? null : vnd(prices.overKmFee),
      cleaningFee: prices.cleaningFee === null ? null : vnd(prices.cleaningFee),
      ownerId,
    })).data
  },

  submitVehicle: async (vehicleId: string) =>
    apiClient.post(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/submit`),

  getVehicleImages: async (vehicleId: string) =>
    (await apiClient.get<OwnerVehicleImage[]>(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/images`)).data,

  uploadVehicleImage: async (vehicleId: string, file: File) => {
    const form = new FormData()
    form.append('file', file)
    return (await apiClient.post<OwnerVehicleImage>(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/images`, form)).data
  },

  setPrimaryVehicleImage: async (vehicleId: string, imageId: string) =>
    apiClient.put(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/images/${encodeURIComponent(imageId)}/primary`),

  removeVehicleImage: async (vehicleId: string, imageId: string) =>
    apiClient.delete(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/images/${encodeURIComponent(imageId)}`),

  setVehicleVisibility: async (vehicleId: string, visible: boolean) =>
    apiClient.post(`/fleet/vehicles/${encodeURIComponent(vehicleId)}/${visible ? 'show' : 'hide'}`),

  getCalendar: async (vehicleId: string, from: string, to: string) =>
    (await apiClient.get<VehicleCalendarEntry[]>(`/availability/vehicles/${encodeURIComponent(vehicleId)}/calendar`, { params: { from, to } })).data,

  blockSchedule: async (vehicleId: string, request: { startTime: string; endTime: string; reason: string; type: 'OwnerBlocked' | 'Maintenance' }) =>
    (await apiClient.post<VehicleCalendarEntry>(`/availability/vehicles/${encodeURIComponent(vehicleId)}/blocks`, request)).data,

  unblockSchedule: async (blockId: string) =>
    apiClient.delete(`/availability/blocks/${encodeURIComponent(blockId)}`),
}
