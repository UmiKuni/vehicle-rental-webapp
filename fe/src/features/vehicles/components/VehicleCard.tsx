import { useState } from 'react'
import { Star, MapPin, Users, Gauge, CarFront, Motorbike } from 'lucide-react'
import type { Vehicle } from '@/types/vehicle.types'
import { useAuth } from '@/shared/contexts/AuthContext'
import { formatDistanceKm } from '../lib/location'

interface VehicleCardProps {
  vehicle: Vehicle
  onBook: (vehicle: Vehicle) => void
  onViewDetails?: (vehicle: Vehicle) => void
}

export function VehicleCard({ vehicle, onBook, onViewDetails }: VehicleCardProps) {
  const { user } = useAuth()
  const verificationRequired = user?.role === 'CUSTOMER' && user.isVerified !== true
  const TypeIcon = vehicle.vehicleType === 'Motorbike' ? Motorbike : CarFront
  const [failedImageUrl, setFailedImageUrl] = useState<string | null>(null)
  const imageUrl = vehicle.imageUrl && failedImageUrl !== vehicle.imageUrl ? vehicle.imageUrl : null
  const formattedPrice = new Intl.NumberFormat('en-US').format(vehicle.pricePerDay)
  const distanceLabel = formatDistanceKm(vehicle.distanceKm)

  return (
    <div className="vehicle-card overflow-hidden bg-card text-card-foreground">
      {/* Vehicle Image with Aspect Ratio & Badges */}
      <div className="vehicle-card-media relative aspect-[16/10] w-full overflow-hidden bg-card">
        {imageUrl ? <img
          src={imageUrl}
          alt={vehicle.name}
          className="vehicle-card-image h-full w-full object-cover"
          loading="lazy"
          onError={() => setFailedImageUrl(imageUrl)}
        /> : <div className="grid h-full w-full place-items-center text-muted-foreground"><TypeIcon size={48} /></div>}

        {/* Fuel / Eco Badge Bottom Right */}
        {vehicle.fuelType && <div className="absolute bottom-2.5 right-2.5">
          <span
            className={`rounded-md px-2 py-0.5 text-[10px] font-bold uppercase tracking-wider shadow-xs ${
              vehicle.fuelType === 'ELECTRIC'
                ? 'bg-emerald-500 text-white'
                : 'bg-zinc-900/80 text-zinc-200'
            }`}
          >
            {vehicle.fuelType === 'ELECTRIC' ? '⚡ EV' : vehicle.fuelType === 'DIESEL' ? 'Diesel' : 'Gasoline'}
          </span>
        </div>}
      </div>

      {/* Content */}
      <div className="py-3 pl-2 pr-2 space-y-4">
        {/* Name & Location */}
        <div>
          <div className="flex items-start justify-between gap-2">
            <button type="button" onClick={() => onViewDetails?.(vehicle)} className="font-bold text-foreground text-sm sm:text-base leading-snug line-clamp-1 text-left hover:text-teal-700">{vehicle.name}</button>
          </div>
          <p className="mt-1 flex items-center gap-1 text-[11px] text-muted-foreground truncate">
            <span>{vehicle.location}</span>
          </p>
          <div className="vehicle-rating-row">
            <div
              className="vehicle-rating-summary"
              aria-label={vehicle.rating > 0 ? `${vehicle.rating.toFixed(1)} out of 5 from ${vehicle.reviewCount ?? 0} reviews` : 'No reviews yet'}
            >
              <Star className="size-3.5 fill-amber-400 text-amber-400" aria-hidden="true" />
              <strong>{vehicle.rating > 0 ? vehicle.rating.toFixed(1) : 'New'}</strong>
              <span>{vehicle.rating > 0 ? `${vehicle.reviewCount ?? 0} reviews` : 'No reviews yet'}</span>
            </div>
            {distanceLabel && <span className="vehicle-distance" aria-label={`${distanceLabel} away`}><MapPin className="size-3" aria-hidden="true" />{distanceLabel}</span>}
          </div>
        </div>

        {/* Specs Row */}
        <div className="grid grid-cols-3 gap-1 rounded-xl bg-muted/50 p-2 text-[11px] text-muted-foreground">
          <div className="flex items-center gap-1.5 justify-center">
            <Users className="size-3.5 text-foreground/70" />
            <span>{vehicle.seats} seats</span>
          </div>
          <div className="flex items-center gap-1.5 justify-center border-x border-border/60">
            <Gauge className="size-3.5 text-foreground/70" />
            <span>{vehicle.transmission === 'AUTOMATIC' ? 'Automatic' : 'Manual'}</span>
          </div>
          <div className="flex items-center gap-1.5 justify-center">
            <TypeIcon className="size-3.5 text-foreground/70" />
            <span className="truncate">{vehicle.brand}</span>
          </div>
        </div>

        {/* Features Chips */}
        {(vehicle.features?.length ?? 0) > 0 && <div className="flex flex-wrap gap-1">
          {vehicle.features!.slice(0, 3).map((f) => (
            <span
              key={f}
              className="rounded-md border border-border/60 bg-background px-1.5 py-0.5 text-[10px] text-muted-foreground"
            >
              {f}
            </span>
          ))}
        </div>}

        {/* Footer: Price & CTA */}
        <div className="vehicle-card-footer flex items-center justify-between border-t border-border/50">
          <div>
            <div className="flex items-baseline gap-1">
              <span className="text-base sm:text-lg font-extrabold text-[#1a8a9d] dark:text-[#22d3ee]">
                {formattedPrice} VND
              </span>
              <span className="text-[10px] text-muted-foreground font-medium">/ day</span>
            </div>
          </div>

          <button
            type="button"
            onClick={() => onBook(vehicle)}
            disabled={verificationRequired}
            title={verificationRequired ? 'Verify your account in Profile before booking.' : undefined}
            className="min-h-[44px] min-w-[100px] rounded-xl bg-[#1a8a9d] px-4 py-2 text-xs font-bold text-white shadow-xs hover:bg-[#147485] active-press transition-colors disabled:cursor-not-allowed disabled:opacity-50"
          >
            Book Now
          </button>
        </div>
      </div>
    </div>
  )
}
