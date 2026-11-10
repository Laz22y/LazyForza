# Map

[简体中文](MAPS.md)

Open Map from the sidebar to use Footprints, Summary and Tracks. Browse Japan and review locally saved driving records.

## Map resources

On first use, select the resources to download. You can also import an existing supported `.lfzmap` package.

| Resource | Contents | Download size |
| --- | --- | ---: |
| Full map | Japan's summer terrain and roads | About 113.50 MiB |
| Roads | Road lines on a transparent background | About 12.91 MiB |

The installer and portable package do not include map resources. Resources are hosted in the companion repository on GitCode and GitHub. Choose a preferred source on the Map page; failed downloads try the other source.

Each tab remembers its base map. Both maps use the same coordinates, so switching them does not change footprint statistics. Zoom, location and region controls are at the lower right. Hover region labels are off by default; enable them to see region outlines and names. Region boundaries are approximate.

## Footprints

Record driving footprints is selected by default in the resource guide. Confirm to start recording live driving, including roads and off-road routes. During a race, footprints and lap analysis save their records independently. Switching pages or disabling lap analysis does not stop footprint recording.

Pause or resume at the top of the page, or turn recording off in Map settings. Saved records remain available. Simulation and telemetry replay do not write to live driving footprints.

Choose Today, Last 7 days, All time or a custom start and end date. Filter by car and view routes or a heatmap. Distance and time cover valid driving data that was received and saved; periods when the app was closed or recording was paused are not reconstructed.

## Summary

Choose a day, week, month, year or custom date range. Dates, months and years without records appear dimmed. They can still be used as the boundaries of a custom range.

| Period | Main content |
| --- | --- |
| Day | Distance, driving time, frequent cars, time of day, speed and individual drives |
| Week | Daily distance, streaks, weekdays and weekends, usual driving times |
| Month | Monthly records, driving rhythm, frequent cars, performance classes and drivetrains |
| Year | Driving calendar, yearly records, monthly distance and favorite cars, and driving preferences |

Keep the overview in view and scroll for details based on available data. Complete route data can also provide ascent, elevation span and visited regions; these are estimates from saved positions. Missing information is not invented.

Play driving distribution to animate your footprints, with duration adapted to the routes. Automatically play summary animations in Map settings controls playback on entry and when switching periods; manual playback remains available. Select a recorded date in the annual calendar to open its daily summary. Other cars opens beside its row.

Summaries are computed locally without calling an AI model.

## Tracks

Tracks starts with a full-map overview. Combine filters for type, region, source and specific tracks, including multiple selections. View built-in official events and personal tracks with route data.

Hover over a route to highlight the whole track. Pause over it to show its name, saved lap count and latest record time. Move into the card to keep it open and select Open lap analysis. Map shortcuts in lap analysis and track lists locate the corresponding route.

## Settings and data

Use the settings button at the top right to manage resources, footprint recording and automatic summary playback. Map controls follow all six accent colors under Settings → General; track types retain their category colors.

- Delete either base map from Map settings or Settings → Maintenance. Footprints and lap records are kept.
- In the data directory, `Maps` holds map resources, `Footprints` holds driving records, and `lazyforza.db` stores their index and settings.
- Recording pauses when the footprint storage limit is reached or disk space is low, keeping saved records.
- Existing lap-record backups do not include footprint files. To move all driving records, exit the app and keep the database together with `Footprints`. Map resources can be downloaded again.

Maps are displayed in the main window; there is no map HUD.
