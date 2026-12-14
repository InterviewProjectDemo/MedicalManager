# Production rollback — calendar notes, 13 December 2026

Taken before the deploy that adds the calendar booking notes and the guide crop images. The image below was the healthy task on ECS before `:latest` moved. Restoring it removes those notes from the build and the crop images from the site.

| | |
| --- | --- |
| Date | 2026-12-13 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/86acff26d8154c4d95c699eefe2d102f` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261213-pre-calendar-notes` |
| Image digest | `sha256:03277059d5bf954eab3ade24d9bc0cd765ca9d47730fb9a7e7fc706e09cee0ca` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `dc2ffc6` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261213-pre-calendar-notes"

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

Confirm the new running task is HEALTHY and its image digest is `sha256:03277059d5bf954eab3ade24d9bc0cd765ca9d47730fb9a7e7fc706e09cee0ca`.

The feature commit message is "Keep the calendar booking notes and the guide crop images with the project." To return the git branch to the code that was in production before this deploy, check out `7ad5b89`. Leave the backup image in ECR either way. The older image `backup-20261213-pre-ai-chat` is unchanged.
