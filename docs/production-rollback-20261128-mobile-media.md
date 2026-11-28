# Production rollback — phone and tablet audio and video, 28 November 2026

Taken before the phone and tablet audio and video device deploy. The image below was the healthy task on ECS before `:latest` moved. Restoring it keeps desktop microphone, speaker, and camera selection, and removes the tap-time access that iPad and Android need.

| | |
| --- | --- |
| Date | 2026-11-28 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/7a8871280c0d4148ab00e3311fd94b0c` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261128-pre-mobile-media` |
| Image digest | `sha256:5929d8735455e8f4d8575ab46d4184171e99dba748c6413cfe9a5ee70e0bdaf6` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `6f481ac` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261128-pre-mobile-media"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:5929d8735455e8f4d8575ab46d4184171e99dba748c6413cfe9a5ee70e0bdaf6`.

The feature commit message is "Let phones and tablets choose and use a microphone, speaker, and camera." To return the git branch to the code that was in production before this deploy, check out `4877869`. Leave the backup image in ECR either way. The older image `backup-20261127-pre-media-devices` is unchanged.
