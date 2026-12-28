import type { VehicleType } from './vehicle.types'

export type BookingStatus = 'PENDING' | 'CONFIRMED' | 'PAID' | 'ACTIVE' | 'IN_PROGRESS' | 'COMPLETED' | 'CANCELLED' | 'REJECTED' | 'EXPIRED'

export interface BookedVehicle {
  id: string
  vehicleType: VehicleType
  name: string
  imageUrl?: string
  pricePerDay: number
}

export interface Booking {
  id: string
  vehicleType: VehicleType
  bookingCode: string
  vehicleId: string
  vehicle: BookedVehicle
  userId: number | string
  customerName: string
  customerPhone: string
  startDate: string
  endDate: string
  totalDays: number
  totalHours: number
  pricePerDay: number
  totalAmount: number
  depositAmount: number
  pickupLocation: string
  status: BookingStatus
  createdAt: string
  note?: string
  purpose: RentalPurpose
  purposeNote?: string
}

export type RentalPurpose = 'Personal' | 'Business' | 'FamilyTrip' | 'AirportTransfer' | 'Event' | 'Other'

export interface CreateBookingPayload {
  vehicleId: string
  startDate: string
  endDate: string
  pickupLocation: string
  note?: string
  purpose: RentalPurpose
  purposeNote?: string
}
