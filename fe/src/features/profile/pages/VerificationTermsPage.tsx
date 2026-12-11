import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { ArrowLeft, ArrowRight } from 'lucide-react'
import { ROUTES } from '@/shared/constants'

const terms = [
  {
    title: 'Using Vehicle Rental',
    paragraphs: [
      'Vehicle Rental helps customers find and book vehicles offered by owners in Vietnam. The app provides search, booking, payment, verification, and rental handover tools. Vehicle details, availability, and prices are confirmed during the booking process.',
      'Use your own account and provide accurate, current contact and rental information. Keep your sign-in details secure. Do not use another person’s identity or driving documents.',
    ],
  },
  {
    title: 'Identity and driving eligibility',
    paragraphs: [
      'Before requesting a booking, a customer must meet the account verification and driving license requirements for the vehicle. The current verification flow asks for a Vietnamese National ID (CCCD) and a driver’s license. Documents are reviewed by an administrator; uploading them does not mean they have been approved.',
      'The driver must have a valid license for the vehicle type and follow the driving rules that apply in Vietnam. Only the person whose account and driving credentials were verified should drive the rented vehicle.',
    ],
  },
  {
    title: 'Listings and booking requests',
    paragraphs: [
      'Owners are responsible for keeping vehicle descriptions, images, prices, and availability accurate. Customers should review the listing, rental dates, pickup location, and full price before sending a request.',
      'A booking request starts in Pending status and temporarily holds the vehicle. The owner may approve or reject it. An approved booking requires payment by the deadline shown in the app. An unanswered or unpaid booking may expire, releasing the hold.',
    ],
  },
  {
    title: 'Prices, payments, and deposits',
    paragraphs: [
      'Prices and payments are shown in Vietnamese dong (VND). Review the quote before confirming: it may include rental charges, applicable fees, and a security deposit. Check the amount and breakdown for your booking before paying through the available payment method, including VNPay.',
      'A security deposit is separate from rental charges. Any deposit return or adjustment follows the completed rental and handover records. A price estimate or an uncompleted payment does not confirm a reservation.',
    ],
  },
  {
    title: 'Pickup, use, and return',
    paragraphs: [
      'The pickup location entered in the booking is shared with the owner so both parties can coordinate the handover. Confirm the vehicle condition and handover details in the app when collecting and returning it. Report any mismatch or damage promptly through the available rental or support flow.',
      'Use the vehicle lawfully and with reasonable care. Follow the agreed rental period and return arrangements. Additional charges, where applicable, are based on the rental terms, pricing rules, and recorded handover details.',
    ],
  },
  {
    title: 'Cancellation and refunds',
    paragraphs: [
      'A customer or owner may cancel when the booking status allows it. The refund or penalty for a customer cancellation depends on the policy attached to that booking and how close cancellation is to the scheduled start. Review the policy and calculated amount in the app before confirming cancellation.',
      'Booking and payment deadlines matter. If a request expires or payment is not completed in time, the vehicle hold can be released. Refunds and deposit adjustments, when due, follow the booking and payment records.',
    ],
  },
  {
    title: 'Personal information and documents',
    paragraphs: [
      'The app uses account, contact, identity, license, booking, payment, and handover information to provide the rental service and review eligibility. Identity and license files are stored privately for administrator review. Booking details needed to arrange a rental, including pickup location and contact information, are available to the people involved in that booking.',
      'Submit only documents you are entitled to provide. If your information changes or verification is rejected, update your account or submit the correct documents before making another booking request.',
    ],
  },
]

export default function VerificationTermsPage() {
  const [accepted, setAccepted] = useState(false)
  const navigate = useNavigate()

  return (
    <main className="mx-auto w-full max-w-2xl px-4 pb-28 pt-5 sm:px-6">
      <Link to={ROUTES.PROFILE} className="inline-flex min-h-10 items-center gap-2 text-sm font-semibold text-muted-foreground hover:text-foreground focus-visible:rounded focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d]">
        <ArrowLeft size={16} aria-hidden="true" /> Step 1/3
      </Link>

      <header className="mt-5 border-b border-border pb-6">
        <h1 className="text-2xl font-bold tracking-tight text-foreground sm:text-3xl">Terms and conditions</h1>
        <p className="mt-3 max-w-prose text-sm leading-6 text-muted-foreground">
          Please read how Vehicle Rental handles accounts, bookings, payments, and vehicle handovers in Vietnam before continuing with verification.
        </p>
      </header>

      <div className="divide-y divide-border">
        {terms.map(({ title, paragraphs }, index) => (
          <section key={title} aria-labelledby={`term-${index}`} className="py-5 sm:py-6">
            <h2 id={`term-${index}`} className="text-base font-bold text-foreground sm:text-lg">{title}</h2>
            <div className="mt-2 space-y-3 text-sm leading-6 text-muted-foreground">
              {paragraphs.map((paragraph) => <p key={paragraph}>{paragraph}</p>)}
            </div>
          </section>
        ))}
      </div>

      <div className="mt-2 space-y-4 border-t border-border pt-6">
        <label className="flex cursor-pointer items-start gap-3 rounded-xl border border-border bg-card p-4">
          <input type="checkbox" checked={accepted} onChange={(event) => setAccepted(event.target.checked)} className="mt-1 size-4 shrink-0 accent-[#1a8a9d] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d]" />
          <span className="text-sm leading-6 text-foreground">I have read these terms and agree to provide my information and documents for account verification.</span>
        </label>
        <button type="button" disabled={!accepted} onClick={() => navigate(ROUTES.VERIFY_IDENTITY)} className="flex min-h-12 w-full items-center justify-center gap-2 rounded-xl bg-[#1a8a9d] px-4 text-sm font-bold text-white transition hover:bg-[#147485] focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#1a8a9d] disabled:cursor-not-allowed disabled:opacity-45">
          Continue to identity verification <ArrowRight size={17} aria-hidden="true" />
        </button>
      </div>
    </main>
  )
}
