using UnityEngine;

/// <summary>
/// One place to ask where the player is and where they are looking, in either camera view.
/// </summary>
public static class PlayerView
{
    /// <summary>
    /// The camera the player sees through (first or third person), with fallbacks to the main camera.
    /// </summary>
    public static Camera GetCamera()
    {
        if (CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.PlayerCamera != null)
            return CameraViewSwitcher.Instance.PlayerCamera;
        if (Camera.main != null)
            return Camera.main;
        return Object.FindAnyObjectByType<Camera>();
    }

    /// <summary>The player's root transform (the capsule), or null if there is no player yet.</summary>
    public static Transform Body()
    {
        if (PlayerHealth.Instance != null)
            return PlayerHealth.Instance.transform;
        if (CameraViewSwitcher.Instance != null)
            return CameraViewSwitcher.Instance.transform;
        return null;
    }

    /// <summary>The player's position, or the world origin if there is no player.</summary>
    public static Vector3 Position()
    {
        Transform body = Body();
        return body != null ? body.position : Vector3.zero;
    }

    /// <summary>True when the first-person camera is active.</summary>
    public static bool IsFirstPerson()
    {
        return CameraViewSwitcher.Instance != null && CameraViewSwitcher.Instance.IsFirstPerson;
    }

    /// <summary>Where shots start: the camera in first person, the hunter's chest in third person.</summary>
    public static Vector3 AimOrigin()
    {
        if (IsFirstPerson())
        {
            Camera cam = GetCamera();
            if (cam != null)
                return cam.transform.position;
        }

        Transform body = Body();
        if (body != null)
            return body.position + Vector3.up * 1.5f;

        Camera fallback = GetCamera();
        return fallback != null ? fallback.transform.position : Vector3.zero;
    }

    /// <summary>
    /// Direction a shot travels. In third person it aims from the chest at whatever is under the crosshair,
    /// so bullets land where the player is looking.
    /// </summary>
    public static Vector3 AimDirection()
    {
        // Converge the body-origin shot on the camera crosshair in third person.
        Camera view = GetCamera();
        if (!IsFirstPerson() && view != null)
        {
            Ray sight = view.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            Vector3 target = sight.GetPoint(500f);
            Transform owner = Body();
            float nearest = 500f;
            foreach (RaycastHit hit in Physics.RaycastAll(sight, 500f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (owner != null && (hit.transform == owner || hit.transform.IsChildOf(owner)))
                    continue;
                if (hit.distance >= nearest)
                    continue;
                nearest = hit.distance;
                target = hit.point;
            }
            Vector3 direction = target - AimOrigin();
            if (Vector3.Dot(direction, sight.direction) > 0.001f)
                return direction.normalized;
            return sight.direction;
        }
        if (IsFirstPerson())
        {
            Camera cam = GetCamera();
            if (cam != null)
                return cam.transform.forward;
        }

        Transform body = Body();
        if (body == null)
        {
            Camera cam = GetCamera();
            return cam != null ? cam.transform.forward : Vector3.forward;
        }

        float pitch = 0f;
        PlayerMove move = body.GetComponent<PlayerMove>();
        if (move != null)
            pitch = move.LookPitch;

        return Quaternion.Euler(pitch, body.eulerAngles.y, 0f) * Vector3.forward;
    }

    /// <summary>Ray from <c>AimOrigin</c> along <c>AimDirection</c>.</summary>
    public static Ray AimRay()
    {
        return new Ray(AimOrigin(), AimDirection());
    }
}
