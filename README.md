# O.S. Auto Repair (OSAutoRepair)

A custom workshop management and public appointment scheduling web application built for **O.S. Auto Repair**, a 5-bay brick-and-mortar automotive repair shop in Burien, WA.

---

## Overview

O.S. Auto Repair streamlines customer appointment intake and technician bay dispatching without requiring customer accounts or third-party scheduling integrations. Public visitors can view shop services and request appointments online, while authenticated technicians manage daily bay assignments, walk-in overrides, multi-day jobs, and legacy tire storage inventory from a protected workspace.

---

## Key Features

### Public Customer Storefront (`[AllowAnonymous]`)
* **Landing Page:** Displays shop overview, Burien location/contact information, operating hours (Tuesday–Saturday, 9:00 AM – 5:00 PM), and active service categories (`Oil` and `Repair`).
* **Self-Service Appointment Booking:** Customers submit contact details, preferred date/time, service category, and issue notes without creating an account.
* **48-Hour Lead-Time & Closure Enforcement:** Blocks bookings earlier than `Today + 2 days`, as well as Sundays, Mondays, and shop holidays stored in `ClosedDates`.
* **Real-Time Slot Availability:** Dynamically filters available 1-hour time slots (`9:00 AM – 4:00 PM` start times, finishing by `5:00 PM`) based on existing bay capacity and service duration.
* **Automated Lowest-Bay Assignment:** Automatically assigns new bookings to the lowest available service bay (`Bay 1`–`Bay 5`) behind the scenes without exposing internal bay numbers to customers.

### Technician Portal (`[Authorize]`)
* **Locked Technician Registration:** Only logged-in technicians can register new technician accounts; public registration is disabled.
* **5-Bay × 8-Hour Spreadsheet Dispatch Grid (`/Dispatch`):**
  * Visual matrix mapping **Bays 1–5** against **9:00 AM – 5:00 PM** hourly range columns (`9:00 – 10:00 AM` through `4:00 – 5:00 PM`).
  * **Click-to-Inspect Slide-Over Drawer:** View customer contact details and issue notes, edit internal `TechnicianServiceNotes` (vehicle/parts info) and `EstimatedCost`, or delete appointments.
  * **Right-Click Context Menu:** Quickly inspect/edit notes, copy an appointment (`Ctrl+C`), or delete an appointment directly from the grid.
  * **Same-Day Walk-In Override:** Schedule walk-in jobs for the current day or any future date on a specific bay, bypassing the 2-day customer lead-time restriction.
  * **Edge-Drag Duration Extension & Cascade Bumping:** Dragging an appointment's right border updates `DurationHours` inside a database transaction and automatically shifts overlapped appointments to an open bay or the next available time slot.
  * **Cross-Day Copy & Paste (`Ctrl+C` / `Ctrl+V`):** Duplicate multi-day repairs onto other dates while linking continuation blocks via `ParentAppointmentId`.
  * **Closed Date Management (`/Dispatch/ClosedDates`):** Add or remove shop holidays to block customer online bookings.
* **Legacy Tire Storage Inventory (`/TireStorage`):**
  * Lightweight CRUD management and search for tracking remaining customer tire sets from a discontinued free storage service until picked up and removed.

---

## Tech Stack & Architecture

* **Framework:** ASP.NET Core 10.0 MVC (C#)
* **Database & ORM:** SQL Server LocalDB + Entity Framework Core (`10.0.15`)
* **Authentication:** ASP.NET Core Identity (`Individual Accounts`)
* **Frontend:** Razor Views, Bootstrap 5, CSS Grid, Vanilla JavaScript (`fetch` API & Pointer Events)
* **Architecture & Standards:**
  * Layered MVC structure (`Models/`, `ViewModels/`, `Services/`, `Controllers/`, `Views/`)
  * Over-posting protection via dedicated ViewModels/DTOs
  * Comprehensive `/// <summary>` XML documentation comments across classes, methods, and properties

---

## Project Structure

```text
OSAutoRepair/
├── Areas/Identity/Pages/Account/   # Scaffolded & [Authorize]-locked technician registration
├── Controllers/                    # HomeController, DispatchController, TireStorageController
├── Data/                           # ApplicationDbContext, EF Core migrations & seed data
├── Models/                         # Appointment, ServiceCategory, ClosedDate, TireStorageItem
├── Services/                       # SchedulingService (availability, auto-bay & cascade logic)
├── ViewModels/                     # PublicBookingViewModel, DispatchViewModels, input DTOs
├── Views/                          # Razor views for Public Storefront, Dispatch Grid & Tire Storage
├── wwwroot/                        # Static assets & dispatch-grid.js
├── Program.cs                      # DI container, Identity & middleware configuration
└── TIME_LOG.md                     # Development hour tracking
```

---

## Getting Started

### Prerequisites
* [.NET 10.0 SDK](https://microsoft.com)
* Visual Studio 2022 / 2026 (with ASP.NET and web development workload) or VS Code
* SQL Server LocalDB

### Local Setup
1. **Clone the repository:**
   ```bash
   git clone https://github.com
   cd OSAutoRepair
   ```
2. **Apply Entity Framework Core migrations:**
   In Visual Studio Package Manager Console:
   ```powershell
   Update-Database
   ```
   Or via the .NET CLI:
   ```bash
   dotnet ef database update
   ```
3. **Run the application:**
   ```bash
   dotnet run
   ```
   * **Public Storefront:** `https://localhost:<port>/`
   * **Technician Login / Dispatch Grid:** `https://localhost:<port>/Dispatch`

---

## Business Rules Summary

| Rule | Public Customers | Technicians |
| :--- | :--- | :--- |
| **Authentication** | None (`[AllowAnonymous]`) | Required (`[Authorize]`) |
| **Advance Lead Time** | Minimum `Today + 2 days` | Same-day walk-ins allowed |
| **Shop Hours** | Tue–Sat, 9:00 AM – 5:00 PM (`9:00 AM – 4:00 PM` start times, finishing by `5:00 PM`) | Tue–Sat, 9:00 AM – 5:00 PM |
| **Bay Selection** | Auto-assigned lowest open bay (`1`–`5`), hidden from UI | Full visibility & control over Bays `1`–`5` |
| **Account Creation** | Disabled | Logged-in technicians only |

---

## Author & License

* **Developer:** Cody Pekarek
* **Client:** O.S. Auto Repair (Burien, WA)
